using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Cuetra.Core.Activity;
using Cuetra.Core.Overlays;
using Cuetra.Core.PngTuber;
using Cuetra.Core.Recipes.Scripting;
using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

/// <summary>Canvas moves: keys on a timeline for a layer's place, size, turn and opacity.</summary>
public class CanvasMoveTests
{
    static CanvasLane Lane(string layer, string prop, params (double T, double V, string Ease)[] keys) =>
        new() { Layer = layer, Prop = prop, Keys = keys.Select(k => new CanvasKey { T = k.T, V = k.V, Ease = k.Ease }).ToList() };

    [Fact]
    public void A_lane_holds_its_first_key_before_it_eases_between_keys_and_holds_its_last_after()
    {
        var lane = Lane("a", CanvasProps.X, (1, 100, Eases.Smooth), (3, 300, Eases.Linear), (4, 0, Eases.Snap));
        Assert.Equal(100, CanvasAnimate.Value(lane, 0));
        Assert.Equal(100, CanvasAnimate.Value(lane, 1));
        Assert.Equal(200, CanvasAnimate.Value(lane, 2), 6);       // halfway, steady
        Assert.Equal(250, CanvasAnimate.Value(lane, 2.5), 6);
        Assert.Equal(300, CanvasAnimate.Value(lane, 3.99));       // a jump waits for its key
        Assert.Equal(0, CanvasAnimate.Value(lane, 4));
        Assert.Equal(0, CanvasAnimate.Value(lane, 99));
    }

    [Fact]
    public void Every_ease_starts_at_0_and_ends_at_1_and_the_overshoots_go_past_1_on_the_way()
    {
        foreach (var e in Eases.All)
        {
            Assert.Equal(0, Eases.At(e, 0), 6);
            Assert.Equal(1, Eases.At(e, 1), 6);
        }
        Assert.Equal(0.5, Eases.At(Eases.Smooth, 0.5), 6);
        Assert.True(Eases.At(Eases.In, 0.5) < 0.5 && Eases.At(Eases.Out, 0.5) > 0.5);
        Assert.Contains(Enumerable.Range(1, 99), i => Eases.At(Eases.Back, i / 100.0) > 1);
        Assert.Contains(Enumerable.Range(1, 99), i => Eases.At(Eases.Elastic, i / 100.0) > 1);
        Assert.Equal(Eases.At(Eases.Smooth, 0.3), Eases.At("made up", 0.3));
        // The PNG Tuber's moves use the same curves.
        Assert.Equal(Eases.At(Eases.Bounce, 0.42), PngAnimate.Ease("bounce", 0.42));
    }

    [Fact]
    public void A_looping_move_wraps_and_a_move_that_plays_once_holds_its_end()
    {
        var once = new CanvasMove { Length = 2 };
        var loop = new CanvasMove { Length = 2, Loop = true };
        Assert.Equal(2, CanvasAnimate.Local(once, 7.5));
        Assert.Equal(1.5, CanvasAnimate.Local(loop, 7.5), 6);
        var layer = new CanvasLayer { Id = "a", X = 5, Y = 6, Opacity = 1 };
        loop.Lanes.Add(Lane("a", CanvasProps.Opacity, (0, 0, Eases.Linear), (2, 1, Eases.Linear)));
        var shown = CanvasAnimate.At(layer, loop, 0.5);
        Assert.Equal(0.25, shown.Opacity, 6);
        Assert.Equal((5.0, 6.0), (shown.X, shown.Y));     // what has no keys stays
        Assert.Equal(1, layer.Opacity);                   // and the layer itself is not changed
    }

    [Fact]
    public void Moves_are_saved_tidied_copied_with_the_canvas_and_sent_to_the_browser_source()
    {
        using var d = new TempUserData();
        var log = new ActivityLog(null);
        var store = new CanvasStore(d.Paths.Canvases, log);
        var c = store.New("Gameplay");
        c.Layers.Add(new CanvasLayer { Id = "a", Name = "Badge" });
        c.Moves.Add(new CanvasMove
        {
            Name = "", Length = 9999, Loop = true,
            Lanes =
            [
                Lane("a", CanvasProps.Rotation, (2, 720, "wobbly"), (0, 0, Eases.Out), (2, 360, Eases.Linear)),
                Lane("a", CanvasProps.Opacity, (1, 5, Eases.Smooth)),
                Lane("gone", CanvasProps.X, (0, 1, Eases.Smooth)),
                Lane("a", "colour", (0, 1, Eases.Smooth)),
            ],
        });
        Assert.Null(store.Save(c));

        var again = new CanvasStore(d.Paths.Canvases, log).Find(c.Id)!;
        var m = Assert.Single(again.Moves);
        Assert.Equal(("Move", CanvasAnimate.LongestMove, true), (m.Name, m.Length, m.Loop));
        Assert.Equal([CanvasProps.Rotation, CanvasProps.Opacity], m.Lanes.Select(l => l.Prop));
        var turn = m.Lanes[0].Keys;
        Assert.Equal([0.0, 2.0], turn.Select(k => k.T));
        Assert.Equal(360, turn[1].V);                    // two keys at one moment: the later one wins
        Assert.Equal(Eases.Linear, turn[1].Ease);
        Assert.Equal(1, m.Lanes[1].Keys[0].V);           // opacity kept between 0 and 1

        var copy = store.Duplicate(c.Id);
        Assert.Equal(360, copy.Moves[0].Lanes[0].Keys[1].V);
        copy.Moves[0].Lanes[0].Keys[1].V = 90;
        Assert.Equal(360, store.Find(c.Id)!.Moves[0].Lanes[0].Keys[1].V);

        using var json = JsonDocument.Parse(store.Json(again, editing: false));
        var sent = json.RootElement.GetProperty("moves")[0];
        Assert.True(sent.GetProperty("loop").GetBoolean());
        var lane = sent.GetProperty("lanes")[0];
        Assert.Equal(("a", "rot"), (lane.GetProperty("l").GetString(), lane.GetProperty("p").GetString()));
        Assert.Equal("[2,360,\"linear\"]", lane.GetProperty("k")[1].GetRawText());
    }

    [Fact]
    public void A_canvas_saved_before_moves_existed_opens_with_none()
    {
        using var d = new TempUserData();
        var folder = Path.Combine(d.Paths.Canvases, "old1");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, CanvasStore.FileName), """{"Version":1,"Id":"old1","Name":"Old","Width":1920,"Height":1080,"Layers":[]}""");
        var c = new CanvasStore(d.Paths.Canvases, new ActivityLog(null)).Find("old1")!;
        Assert.Empty(c.Moves);
    }

    [Fact]
    public void The_browser_source_plays_moves_with_the_same_curves_as_Cuetra()
    {
        Assert.Contains("cuetraCanvas", CanvasPage.Html);
        Assert.Contains("seek:", CanvasPage.Html);
        Assert.Contains("requestAnimationFrame(frame)", CanvasPage.Html);

        // The page's own easing code, run in Node, gives the numbers the editor shows.
        Assert.True(NodeFinder.Find() is not null, "These tests need Node.js 18 or later installed (nodejs.org).");
        var html = CanvasPage.Html;
        var from = html.IndexOf("const EASE = {", StringComparison.Ordinal);
        var to = html.IndexOf("// Where every move puts one layer", StringComparison.Ordinal);
        Assert.True(from > 0 && to > from, "The page's easing code moved; update this test.");
        var lanes = new[]
        {
            Lane("a", "x", (0, 0, Eases.Smooth), (1, 100, Eases.Back), (2, -50, Eases.Elastic), (3, 10, Eases.Bounce), (4, 20, Eases.In), (5, 80, Eases.Out), (6, 0, Eases.Snap), (7, 5, Eases.Linear)),
        };
        var times = Enumerable.Range(0, 81).Select(i => i * 0.1).ToList();
        var keys = JsonSerializer.Serialize(lanes[0].Keys.Select(k => new object[] { k.T, k.V, k.Ease }));
        var script = html[from..to] + $"\nconst k = {keys};\nconsole.log(JSON.stringify([{string.Join(",", times.Select(t => t.ToString(CultureInfo.InvariantCulture)))}].map(t => laneValue(k, t))));\n"
            + "console.log(JSON.stringify([local({len: 2, loop: true}, 7.5), local({len: 2, loop: false}, 7.5)]));\n";
        var file = Path.Combine(Path.GetTempPath(), $"cuetra-ease-{Guid.NewGuid():N}.js");
        File.WriteAllText(file, script, Encoding.UTF8);
        try
        {
            var start = new ProcessStartInfo(NodeFinder.Find()!.File) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
            start.ArgumentList.Add(file);
            using var node = Process.Start(start)!;
            var output = node.StandardOutput.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries);
            node.WaitForExit(20000);
            Assert.True(node.ExitCode == 0, node.StandardError.ReadToEnd());
            var page = JsonSerializer.Deserialize<double[]>(output[0])!;
            for (var i = 0; i < times.Count; i++) Assert.Equal(CanvasAnimate.Value(lanes[0], times[i]), page[i], 6);
            Assert.Equal([1.5, 2.0], JsonSerializer.Deserialize<double[]>(output[1])!);
        }
        finally { File.Delete(file); }
    }

    // ------------------------------------------------------------------ the editor's timeline

    static async Task<(AppSession Session, PresentationTests.FakeShell Ui, TempUserData Data, CanvasesPage Page, CanvasLayer Layer)> Editor()
    {
        var (session, _, ui, d) = await PresentationTests.Open();
        var page = new CanvasesPage(session, ui);
        page.NewCanvas.Execute(null);
        page.AddShape.Execute(null);
        page.KeepRatio = false;
        page.LayerW = 200; page.LayerH = 100; page.LayerX = 100; page.LayerY = 100;   // sizing keeps the middle, so place it last
        return (session, ui, d, page, page.Selected!);
    }

    static CanvasLayer Saved(AppSession session, CanvasesPage page) => session.Host.Canvases.Find(page.Canvas!.Id)!.Layers.Single();

    [Fact]
    public async Task A_diamond_makes_a_move_and_a_key_and_changing_the_layer_later_on_sets_a_second_key()
    {
        var (session, _, d, page, layer) = await Editor();
        await using (session) using (d)
        {
            Assert.False(page.HasMove);
            Assert.False(page.KeyX.IsKeyed);
            page.KeyX.Toggle.Execute(null);                   // no move yet: one is made
            Assert.True(page.HasMove);
            Assert.Equal("Move 1", page.MoveName);
            Assert.True(page.KeyX.IsHere);
            Assert.True(page.KeyX.IsKeyed);
            Assert.False(page.KeyY.IsKeyed);

            page.Time = 2;
            Assert.False(page.KeyX.IsHere);
            page.LayerX = 700;                                 // keyed: a key at 2 s, the layer stays where it was
            page.LayerY = 300;                                 // not keyed: the layer itself moves
            var move = page.OpenMove!;
            Assert.Equal([(0.0, 100.0), (2.0, 700.0)], move.LaneOf(layer.Id, CanvasProps.X)!.Keys.Select(k => (k.T, k.V)));
            Assert.Null(move.LaneOf(layer.Id, CanvasProps.Y));
            Assert.Equal((100.0, 300.0), (Saved(session, page).X, Saved(session, page).Y));

            page.Time = 1;
            Assert.Equal(400, page.LayerX);                    // halfway, smooth
            Assert.Contains("\"t\":1", page.StageSeek);
            Assert.Contains(move.Id, page.StageSeek);

            // The served page gets the move; the stage gets where the playhead is.
            using var json = JsonDocument.Parse(session.Host.Canvases.Json(session.Host.Canvases.Find(page.Canvas!.Id)!, editing: true));
            Assert.Equal(2, json.RootElement.GetProperty("moves")[0].GetProperty("lanes")[0].GetProperty("k").GetArrayLength());

            page.Undo();
            Assert.Equal(100, Saved(session, page).Y);        // the Y change undone first
            page.Undo();
            Assert.Single(page.OpenMove!.LaneOf(layer.Id, CanvasProps.X)!.Keys);
        }
    }

    [Fact]
    public async Task Dragging_on_the_stage_at_the_playhead_moves_the_keyed_layer_by_setting_a_key()
    {
        var (session, _, d, page, layer) = await Editor();
        await using (session) using (d)
        {
            page.Snap = false;
            page.KeyX.Toggle.Execute(null);
            page.KeyY.Toggle.Execute(null);
            page.Time = 1.5;
            Assert.True(page.StagePress(150, 150));
            page.StageDrag(250, 200, shift: false, alt: false);
            page.StageRelease();
            var move = page.OpenMove!;
            Assert.Equal(200, move.LaneOf(layer.Id, CanvasProps.X)!.Keys.Single(k => k.T == 1.5).V);
            Assert.Equal(150, move.LaneOf(layer.Id, CanvasProps.Y)!.Keys.Single(k => k.T == 1.5).V);
            Assert.Equal((100.0, 100.0), (Saved(session, page).X, Saved(session, page).Y));
            Assert.Equal(200, page.LayerX);

            // The handles and hit tests follow what shows: the layer is now at 200,150 at this moment.
            Assert.False(page.StagePress(120, 120));
            Assert.True(page.StagePress(300, 200));
            page.StageRelease();
            page.Undo();
            page.Undo();
            Assert.Equal(100, page.LayerX);
        }
    }

    [Fact]
    public async Task Keys_are_picked_dragged_in_time_eased_and_deleted_on_the_timeline()
    {
        var (session, _, d, page, layer) = await Editor();
        await using (session) using (d)
        {
            page.KeyX.Toggle.Execute(null);
            page.MoveLength = 4;
            page.TimelineWidth = 400;                          // 100 pixels a second
            page.Time = 2;
            page.LayerX = 500;
            var row = page.Tracks.Single(t => t.Prop == CanvasProps.X);
            Assert.Equal("Shape", row.LayerName);
            Assert.Equal([0.0, 200.0], row.Keys.Select(k => k.Left));
            Assert.Equal(6, page.Tracks.Count);                // the picked layer shows all its properties

            page.TimelinePress(page.Tracks.Single(t => t.Prop == CanvasProps.X), 203);
            Assert.True(page.HasPickedKey);
            Assert.Contains("X at", page.PickedKeyText);
            page.TimelineDrag(301);
            page.TimelineRelease();
            var lane = page.OpenMove!.LaneOf(layer.Id, CanvasProps.X)!;
            Assert.Equal(3, lane.Keys[1].T, 3);                // to the nearest frame
            Assert.Equal(3, session.Host.Canvases.Find(page.Canvas!.Id)!.Moves[0].Lanes[0].Keys[1].T, 3);

            page.KeyEaseIndex = Eases.All.ToList().IndexOf(Eases.Bounce);
            Assert.Equal(Eases.Bounce, lane.Keys[1].Ease);
            Assert.Equal("Bounce", page.EaseTitles[page.KeyEaseIndex]);

            page.Undo();                                       // the ease
            page.Undo();                                       // the drag, as one step
            Assert.Equal(2, page.OpenMove!.LaneOf(layer.Id, CanvasProps.X)!.Keys[1].T, 3);

            page.TimelinePress(page.Tracks.Single(t => t.Prop == CanvasProps.X), 200);
            Assert.True(page.Key("Delete", false, false, false));
            Assert.Single(page.OpenMove!.LaneOf(layer.Id, CanvasProps.X)!.Keys);
            Assert.Single(page.Canvas!.Layers);                // Delete took the key, not the layer

            page.TimelinePress(null, 150);                     // the ruler scrubs
            Assert.Equal(1.5, page.Time, 3);
            page.TimelineDrag(900);
            Assert.Equal(4, page.Time, 3);                     // not past the end
            page.TimelineRelease();
        }
    }

    [Fact]
    public async Task Play_follows_the_clock_loops_or_stops_at_the_end_and_keys_step_the_playhead()
    {
        var (session, ui, d, page, layer) = await Editor();
        await using (session) using (d)
        {
            var now = 10.0;
            page.Clock = () => now;
            page.NewMove.Execute(null);
            page.MoveLength = 2;
            page.PlayPause.Execute(null);
            Assert.True(page.Playing);
            now = 11.25;
            page.Tick();
            Assert.Equal(1.25, page.Time, 6);
            now = 13;
            page.Tick();
            Assert.Equal(2, page.Time, 6);
            Assert.False(page.Playing);                        // once: it stops at the end

            page.MoveLoop = true;
            Assert.True(page.Key("Space", false, false, false));
            now = 14.5;
            page.Tick();
            Assert.Equal(1.5, page.Time, 6);                   // from the end it starts over
            Assert.True(page.Playing);
            page.Key("Space", false, false, false);
            Assert.False(page.Playing);

            page.Key("Home", false, false, false);
            Assert.Equal(0, page.Time);
            page.Key("OemPeriod", false, false, false);
            Assert.Equal(CanvasesPage.FrameSeconds, page.Time, 6);
            page.KeyX.Toggle.Execute(null);
            page.Key("End", false, false, false);
            page.KeyY.Toggle.Execute(null);
            page.Key("Home", false, false, false);
            page.Key("OemPeriod", false, true, false);         // Shift+. to the next key
            Assert.Equal(CanvasesPage.FrameSeconds, page.Time, 3);
            page.Key("OemPeriod", false, true, false);
            Assert.Equal(2, page.Time, 3);
            page.Key("OemComma", false, true, false);
            Assert.Equal(CanvasesPage.FrameSeconds, page.Time, 3);

            page.Key("K", false, false, false);                // K keys the place here
            Assert.True(page.KeyY.IsHere && page.KeyX.IsHere);
        }
    }

    [Fact]
    public async Task Moves_are_made_switched_renamed_and_deleted_and_a_copied_layer_brings_its_keys()
    {
        var (session, _, d, page, layer) = await Editor();
        await using (session) using (d)
        {
            page.KeyOpacity.Toggle.Execute(null);
            page.Time = 1;
            page.LayerOpacity = 0;
            page.NewMove.Execute(null);
            Assert.Equal(["Move 1", "Move 2"], page.MoveNames);
            Assert.Equal(1, page.MoveIndex);
            Assert.Equal(100, page.LayerOpacity);              // Move 2 has no keys: the layer as it is
            page.MoveName = "Spin";
            page.MoveIndex = 0;
            page.Time = 1;
            Assert.Equal(0, page.LayerOpacity);

            page.DuplicateLayer();
            var copy = page.Selected!;
            Assert.NotEqual(layer.Id, copy.Id);
            Assert.Equal(2, page.Canvas!.Moves[0].Lanes.Count);
            Assert.Equal(0, page.LayerOpacity);                // the copy fades like the first one

            page.MoveIndex = 1;
            page.DeleteMove.Execute(null);
            Assert.Equal(["Move 1"], page.MoveNames);
            Assert.Contains("Deleted the move Spin", page.Message);
            page.Undo();
            Assert.Equal(["Move 1", "Spin"], page.MoveNames);

            page.DeleteLayer(copy.Id);                         // its keys go with it
            Assert.Single(session.Host.Canvases.Find(page.Canvas!.Id)!.Moves[0].Lanes);
        }
    }
}
