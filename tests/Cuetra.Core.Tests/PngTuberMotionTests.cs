using System.Text.Json;
using Cuetra.Core.Activity;
using Cuetra.Core.Hosting;
using Cuetra.Core.PngTuber;
using Cuetra.Core.Recipes;
using Cuetra.Presentation;
using Xunit;

namespace Cuetra.Core.Tests;

/// <summary>PNG Tuber slice 5: blinking, idle and talking motion, springy parts and keyframed moves.</summary>
public class PngTuberMotionTests
{
    static byte[] Png(int w, int h)
    {
        var b = new byte[64];
        new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, (byte)'I', (byte)'H', (byte)'D', (byte)'R' }.CopyTo(b, 0);
        b[16] = (byte)(w >> 24); b[17] = (byte)(w >> 16); b[18] = (byte)(w >> 8); b[19] = (byte)w;
        b[20] = (byte)(h >> 24); b[21] = (byte)(h >> 16); b[22] = (byte)(h >> 8); b[23] = (byte)h;
        return b;
    }

    static string Temp(string name, byte[] bytes)
    {
        var dir = Path.Combine(Path.GetTempPath(), "cuetra-tests", Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, name);
        File.WriteAllBytes(file, bytes);
        return file;
    }

    [Fact]
    public void Motions_ease_and_keys_do_the_sums_the_browser_source_does()
    {
        // Breathe grows a little taller than wider; none and strength 0 do nothing.
        var breathe = PngAnimate.Motion(new PngPartMotion { Idle = "breathe", Strength = 100 }, 0.8, 0);
        Assert.True(breathe.Sy > breathe.Sx && breathe.Sx > 1);
        Assert.Equal(PngPose.None, PngAnimate.Motion(new PngPartMotion(), 3, 1));
        Assert.Equal(PngPose.None, PngAnimate.Motion(new PngPartMotion { Idle = "float", Talk = "bounce", Strength = 0 }, 1.3, 1));

        // Talking motions only move while talking; a hop is one jump just after talking starts.
        var bounce = new PngPartMotion { Talk = "bounce", Strength = 100 };
        Assert.Equal(PngPose.None, PngAnimate.Motion(bounce, 0.2, talk: 0));
        Assert.True(PngAnimate.Motion(bounce, 0.2, talk: 1).Dy < 0);
        var hop = new PngPartMotion { Talk = "hop", Strength = 100 };
        Assert.Equal(-30, PngAnimate.Motion(hop, 5, 1, sinceTalk: PngAnimate.HopSeconds / 2).Dy, 3);
        Assert.Equal(0, PngAnimate.Motion(hop, 5, 1, sinceTalk: 1).Dy);

        Assert.Equal(0, PngAnimate.Ease("snap", 0.99));
        Assert.Equal(0.25, PngAnimate.Ease("linear", 0.25));
        Assert.Equal(0.5, PngAnimate.Ease("smooth", 0.5), 6);
        Assert.Equal(1, PngAnimate.Ease("bounce", 1), 6);

        // Keys: before the first and after the last hold still; between, eased into the later key.
        var move = new PngMove { Length = 1, Lanes = { new PngLane { Part = "hand", Keys =
        {
            new PngKey { T = 0.2, X = 0, Turn = 0, Size = 100 },
            new PngKey { T = 0.6, X = 40, Turn = -20, Size = 150, Ease = "linear" },
        } } } };
        Assert.Equal(0, PngAnimate.Key(move, "hand", 0).Dx);
        var mid = PngAnimate.Key(move, "hand", 0.4);
        Assert.Equal(20, mid.Dx, 6);
        Assert.Equal(-10, mid.Turn, 6);
        Assert.Equal(1.25, mid.Sx, 6);
        Assert.Equal(40, PngAnimate.Key(move, "hand", 0.9).Dx);
        Assert.Equal(PngPose.None, PngAnimate.Key(move, "head", 0.4));
        Assert.Equal(1, PngAnimate.Length(move));
        move.Lanes[0].Keys.Add(new PngKey { T = 2.5 });
        Assert.Equal(2.5, PngAnimate.Length(move));   // a key past the end makes it longer
    }

    [Fact]
    public void A_springy_part_lags_behind_its_group_and_settles_back()
    {
        var a = new PngAvatar { Mode = PngAvatar.PartsMode };
        var head = new PngPart { Id = "head", Name = "Head", IsGroup = true, X = 400, Y = 300 };
        var hair = new PngPart { Id = "hair", Name = "Hair", X = 0, Y = -50, Springy = true, Wobble = 50 };
        head.Parts.Add(hair);
        a.Parts.Add(head);
        var nod = new PngMove { Length = 1, Lanes = { new PngLane { Part = "head", Keys = { new PngKey { T = 0, X = 0 }, new PngKey { T = 0.1, X = 60, Ease = "linear" } } } } };
        var springs = new Dictionary<string, PngSpring>();

        PngAnimate.Poses(a, 0, PngTalk.Quiet, nod, 0, springs, 0);
        var poses = PngAnimate.Poses(a, 0.05, PngTalk.Quiet, nod, 0.05, springs, 0.05);
        Assert.True(poses["head"].Dx > 0);
        Assert.True(poses["hair"].Dx < 0, "the hair is left behind when the head moves right");

        // Held still for a while, it comes back to its own place.
        for (var t = 0.1; t < 4; t += 1 / 30.0) poses = PngAnimate.Poses(a, t, PngTalk.Quiet, nod, 0.1, springs, 1 / 30.0);
        Assert.True(!poses.ContainsKey("hair") || Math.Abs(poses["hair"].Dx) < 0.5);

        // The part being dragged on the stage stays still.
        Assert.False(PngAnimate.Poses(a, 0.05, PngTalk.Quiet, nod, 0.05, null, 0, skip: "head").ContainsKey("head"));

        // Poses carry into the place math, children with their group.
        var moved = PngPlace.Pivot(a, hair, new Dictionary<string, PngPose> { ["head"] = new(Dx: 60) });
        Assert.Equal((460.0, 250.0), moved);
    }

    [Fact]
    public void A_new_avatar_starts_without_motion_so_layers_in_a_group_move_together()
    {
        using var d = new TempUserData();
        using var all = new PngTuberAvatars(d.Paths.PngTuber, new ActivityLog(), watch: false);
        Assert.Equal(("none", "none"), (all.Shown.Avatar.Main().Motion.Idle, all.Shown.Avatar.Main().Motion.Talk));
        var next = all.Add("Second").Avatar!;
        Assert.Equal(("none", "none"), (next.Avatar.Main().Motion.Idle, next.Avatar.Main().Motion.Talk));
        Assert.Equal(false, next.Variable("pngHop"));
    }

    [Fact]
    public async Task Blink_moves_and_motion_live_in_the_avatar_the_browser_source_and_the_triggers()
    {
        using var d = new TempUserData();
        var fired = new List<(string Type, Dictionary<string, object?> Data)>();
        // An avatar from before motions: Hop was its own switch, on by default.
        Directory.CreateDirectory(Path.Combine(d.Paths.PngTuber, "default"));
        File.WriteAllText(Path.Combine(d.Paths.PngTuber, "default", "avatar.json"), """{ "motion": { "talkHop": true, "hopPixels": 15 } }""");
        using var tuber = new PngTuberService(d.Paths.PngTuber, new ActivityLog(), watch: false)
        {
            Publish = (type, data) => { lock (fired) fired.Add((type, data)); return Task.CompletedTask; },
        };
        var main = tuber.Avatar.Main();
        Assert.Equal(("hop", 50), (main.Motion.Talk, main.Motion.Strength));
        Assert.False(tuber.Avatar.Motion.TalkHop);
        Assert.Equal(true, tuber.Variable("pngHop"));

        // A Blink picture: shown while blinking, else the usual one.
        tuber.AddPicture(PngTuberService.Quiet, Temp("open.png", Png(400, 400)));
        Assert.StartsWith("Added", tuber.AddPicture(PngTuberService.Blink, Temp("shut.png", Png(400, 400))));
        Assert.Equal(PngTuberService.Blink, main.Showing("default", talking: true, blinking: true)!.When);
        Assert.Equal(PngTuberService.Quiet, main.Showing("default", talking: true, blinking: false)!.When);

        // Moves: make one, give it a hotkey that does not clash, play it, it finishes by itself.
        var wave = tuber.AddMove("Wave")!;
        Assert.Equal("Wave 2", tuber.AddMove("Wave")!.Name);
        wave.Length = 0.2;
        wave.Lanes.Add(new PngLane { Part = main.Id, Keys = { new PngKey { T = 0.1, X = 30 } } });
        var happy = tuber.AddExpression("Happy")!;
        Assert.Null(tuber.SetHotkey(happy, "Ctrl+Shift+1"));
        Assert.Contains("already picks Happy", tuber.SetMoveHotkey(wave, "Ctrl+Shift+1"));
        Assert.Null(tuber.SetMoveHotkey(wave, "Ctrl+Shift+W"));
        Assert.Contains("already plays Wave", tuber.SetHotkey(happy, "Ctrl+Shift+W"));
        Assert.Contains(tuber.MoveHotkeys(), h => h.Move == wave);

        var seq = tuber.MoveNow.Seq;
        Assert.True(tuber.Pressed("Ctrl+Shift+W"));
        Assert.Same(wave, tuber.PlayingMove);
        Assert.Equal(seq + 1, tuber.MoveNow.Seq);
        Assert.Equal("Wave", tuber.Variable("pngMove"));
        var live = JsonDocument.Parse(tuber.LiveJson()).RootElement;
        Assert.Equal(wave.Id, live.GetProperty("move").GetString());
        for (var i = 0; i < 100 && tuber.PlayingMove is not null; i++) await Task.Delay(20);
        Assert.Null(tuber.PlayingMove);
        await Task.Delay(50);
        lock (fired)
        {
            Assert.Contains(fired, f => f.Type == PngTuberService.MoveStartedType && (string?)f.Data["pngMoveBy"] == "hotkey");
            Assert.Contains(fired, f => f.Type == PngTuberService.MoveFinishedType && (bool?)f.Data["pngMoveStopped"] == false);
        }

        // A looping move plays until stopped; an expression can start a move.
        wave.WhenExpression = happy.Id;
        tuber.SetExpression("Happy");
        Assert.Same(wave, tuber.PlayingMove);
        tuber.PlayMove("Wave", loop: true);
        await Task.Delay(300);
        Assert.Same(wave, tuber.PlayingMove);
        tuber.StopMove("test");
        Assert.Null(tuber.PlayingMove);
        lock (fired) Assert.Contains(fired, f => f.Type == PngTuberService.MoveFinishedType && (bool?)f.Data["pngMoveStopped"] == true);

        // Blink now bumps the browser sources.
        var blink = JsonDocument.Parse(tuber.LiveJson()).RootElement.GetProperty("blink").GetInt32();
        tuber.BlinkNow();
        Assert.Equal(blink + 1, JsonDocument.Parse(tuber.LiveJson()).RootElement.GetProperty("blink").GetInt32());

        // /pngtuber.json carries blink, moves and each part's motion.
        var json = JsonSerializer.Serialize(tuber.Data());
        Assert.Contains("\"blink\":{\"on\":true", json);
        Assert.Contains("\"moves\":[{\"id\":\"" + wave.Id, json);
        Assert.Contains("\"talk\":\"hop\"", json);
        Assert.Contains("\"springy\":false", json);
        foreach (var name in PngTuberService.VariableNames) Assert.NotNull(tuber.Variable(name));

        // Deleting a part takes its lanes out of every move.
        tuber.SetMode(true);
        var hand = tuber.AddPart("Hand")!;
        wave.Lanes.Add(new PngLane { Part = hand.Id, Keys = { new PngKey() } });
        tuber.RemovePart(hand);
        Assert.Null(wave.LaneOf(hand.Id));

        // The browser source plays it all in one loop, with no old hop left over.
        Assert.Contains("requestAnimationFrame(frame)", PngTuberSource.Html);
        Assert.Contains("'blink'", PngTuberSource.Html);
        Assert.DoesNotContain("hop()", PngTuberSource.Html);
    }

    [Fact]
    public async Task Steps_play_and_stop_moves_set_motion_and_blink()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var t = host.PngTuber;
        var nod = t.AddMove("Nod")!;
        nod.Loop = true;
        host.Store.Save(new Recipe { Id = "m", Name = "Moves", Steps =
        {
            Make.Step("pngtuber.move-play", ("move", "%which%")),
            Make.Step("log", ("message", "MOVE=%pngMove%")),
            Make.Step("pngtuber.motion", ("idle", "sway"), ("talk", "squash"), ("strength", "+10"), ("speed", "1.5")),
            Make.Step("pngtuber.blink", ("do", "off")),
            Make.Step("pngtuber.setting", ("setting", "blink every"), ("value", "6")),
            Make.Step("pngtuber.setting", ("setting", "hop"), ("value", "on")),
            Make.Step("log", ("message", "IDLE=%pngIdleMotion% BLINK=%pngBlink%")),
        } });
        host.Store.Save(new Recipe { Id = "stop", Name = "Stop", Steps = { Make.Step("pngtuber.move-stop"), Make.Step("log", ("message", "STOPPED=%pngMove%")) } });
        host.Store.Save(new Recipe { Id = "bad", Name = "Bad", Steps = { Make.Step("pngtuber.move-play", ("move", "Dab")) } });
        host.Store.Save(new Recipe { Id = "bad2", Name = "Bad2", Steps = { Make.Step("pngtuber.motion", ("idle", "spin")) } });
        host.Store.Save(new Recipe { Id = "pic", Name = "Pic", Steps = { Make.Step("pngtuber.picture", ("when", "blink"), ("file", Temp("shut.png", Png(200, 200)))) } });
        host.ReloadRecipes();

        var r = await host.Runtime.RunAsync("m", new Dictionary<string, object?> { ["which"] = "nod" });
        Assert.True(r.Success, r.Error);
        Assert.Same(nod, t.PlayingMove);
        var m = t.Avatar.Main().Motion;
        Assert.Equal(("sway", "squash, hop", 50, 1.5), (m.Idle, m.Talk, m.Strength, m.Speed));   // the Hop setting adds hop beside the other talking motions
        Assert.False(t.Avatar.Blink.On);
        Assert.Equal(6, t.Avatar.Blink.EverySeconds);
        var log = string.Join("\n", host.Activity.Snapshot().Select(e => e.Message));
        Assert.Contains("MOVE=Nod", log);
        Assert.Contains("IDLE=sway BLINK=false", log);

        Assert.True((await host.Runtime.RunAsync("stop")).Success);
        Assert.Null(t.PlayingMove);
        Assert.Contains("STOPPED=Nod", string.Join("\n", host.Activity.Snapshot().Select(e => e.Message)));
        Assert.Contains("no move called \"Dab\". The PNG Tuber has Nod", (await host.Runtime.RunAsync("bad")).Error);
        Assert.Contains("While idle takes none, breathe, float, sway", (await host.Runtime.RunAsync("bad2")).Error);
        Assert.True((await host.Runtime.RunAsync("pic")).Success);
        Assert.NotNull(t.Avatar.Main().For("default", PngTuberService.Blink));

        Assert.Contains(Catalog.Triggers, tr => tr.Type == PngTuberService.MoveFinishedType);
        Assert.Equal(NameList.PngMove, NameLists.Of("pngtuber.move-play", "move"));
    }

    [Fact]
    public async Task The_page_sets_keys_by_dragging_on_the_stage_and_plays_motion_and_blinks()
    {
        var (session, _, ui, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var tuber = session.Host.PngTuber;
            var page = new PngTuberPage(session, ui);
            ui.NextOpenPath = Temp("me.png", Png(400, 400));
            page.PickQuiet.Execute(null);
            var main = tuber.Avatar.Main();
            var (x, y) = (main.X, main.Y);

            // A new move opens under the stage with the avatar's lane ready.
            page.AddMove.Execute(null);
            Assert.True(page.HasEditingMove);
            Assert.Equal("Move", page.MoveName);
            Assert.Equal("Whole avatar", Assert.Single(page.Lanes).Name);

            // Halfway along, drag the avatar: that sets a key, and the avatar's own place stays.
            page.SetPlayhead(0.5);
            Assert.Equal("1.00 s", page.TimeText);
            Assert.True(page.StagePress(x, y));
            page.StageDrag(x + 40, y - 10);
            page.EndMove();
            Assert.Equal((x, y), (main.X, main.Y));
            var key = Assert.Single(page.EditingMove!.LaneOf(main.Id)!.Keys);
            Assert.Equal((1.0, 40.0, -10.0, 100.0), (key.T, key.X, key.Y, key.Size));
            Assert.Single(page.Lanes[0].Keys);
            Assert.True(page.HasPickedKey);
            page.KeyEase = "bounce";
            Assert.Equal("bounce", key.Ease);

            // Dragging again at the same moment moves that key on from where it was.
            Assert.True(page.StagePress(x + 40, y - 10));
            page.StageDrag(x + 50, y - 10);
            page.EndMove();
            var again = Assert.Single(page.EditingMove!.Lanes[0].Keys);
            Assert.Equal((50.0, "bounce"), (again.X, again.Ease));   // the easing stays with the key

            // A click with no drag sets nothing.
            page.SetPlayhead(0);
            Assert.True(page.StagePress(x, y));
            page.EndMove();
            Assert.Single(page.EditingMove!.Lanes[0].Keys);

            // Name, length, loop, a hotkey and the expression it plays with.
            page.MoveName = "Wave";
            page.MoveLength = 3;
            page.MoveLoop = true;
            page.MoveHotkey = "Ctrl+Shift+W";
            page.MoveWhen = "Normal";
            var wave = tuber.Avatar.FindMove("Wave")!;
            Assert.Equal((3.0, true, "Ctrl+Shift+W", "default"), (wave.Length, wave.Loop, wave.Hotkey, wave.WhenExpression));
            Assert.Equal("Wave", Assert.Single(page.Moves).Name);
            Assert.False(page.HasPickedKey);   // moving the playhead let go of it
            page.Lanes[0].Keys[0].Pick.Execute(null);
            Assert.Equal("Key at 1 s", page.KeyTitle);
            page.DeleteKey.Execute(null);
            Assert.Empty(wave.Lanes);

            // Motion: pick Breathe and the stage breathes; Motion off holds it still.
            page.Moves[0].Pick.Execute(null);   // close the move
            Assert.False(page.HasEditingMove);
            page.IdleChoices.Single(c => c.Kind == "breathe").IsChecked = true;
            Assert.Equal("breathe", main.Motion.Idle);
            page.Animate(10);
            page.Animate(10.8);
            Assert.NotEqual(Affine.Identity, page.SimpleMotion);
            page.MotionPreview = false;
            Assert.Equal(Affine.Identity, page.SimpleMotion);
            page.MotionPreview = true;

            // Blink: with a Blink picture the stage shuts its eyes now and then.
            ui.NextOpenPath = Temp("shut.png", Png(400, 400));
            page.PickBlink.Execute(null);
            Assert.NotNull(page.BlinkFile);
            page.BlinkEvery = 1;
            var blinked = false;
            for (var t = 20.0; t < 24 && !blinked; t += 0.03)
            {
                page.Animate(t);
                blinked |= Path.GetFileName(page.ShownFile ?? "") == tuber.Avatar.Main().For("default", PngTuberService.Blink)!.File;
            }
            Assert.True(blinked);

            // Delete asks first.
            page.Moves[0].Pick.Execute(null);
            ui.Answers.Enqueue(dlg => dlg.Ok.Execute(null));
            page.DeleteMove.Execute(null);
            Assert.Empty(tuber.Avatar.Moves);
            Assert.True(page.HasNoMoves);
        }
    }
}
