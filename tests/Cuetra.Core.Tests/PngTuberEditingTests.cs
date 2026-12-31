using Cuetra.Core.PngTuber;
using Cuetra.Core.Recipes;
using Cuetra.Presentation;
using Xunit;

namespace Cuetra.Core.Tests;

/// <summary>The PNG Tuber editor's keys, undo, snap to grid, folding panels, frame rate and motions that add up.</summary>
public class PngTuberEditingTests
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
    public async Task A_closed_page_skips_refreshes_while_you_talk_and_catches_up_when_opened()
    {
        var (session, _, ui, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var page = new PngTuberPage(session, ui);
            var raised = 0;
            page.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(PngTuberPage.IsTalking)) raised++; };

            // Closed: the mouth opening and shutting does no work on the page.
            session.Host.PngTuber.TalkFor(5000);
            Assert.True(session.Host.PngTuber.IsTalking);
            Assert.Equal(0, raised);

            // Opening it catches up at once and shows the mouth open.
            page.OnShown();
            Assert.True(raised > 0);
            Assert.True(page.IsTalking);

            // Open: the page follows along.
            var before = raised;
            session.Host.PngTuber.TestTalk();
            await PresentationTests.Until(() => raised > before);
            page.OnHidden();
        }
    }

    [Fact]
    public async Task Keys_flip_turn_and_size_and_Ctrl_Z_and_Ctrl_Y_take_them_back_and_forth()
    {
        var (session, _, ui, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var main = () => session.Host.PngTuber.Avatar.Main();
            var page = new PngTuberPage(session, ui);
            ui.NextOpenPath = Temp("me.png", Png(400, 400));
            page.PickQuiet.Execute(null);

            Assert.True(page.Key("H", false, false, false, onStage: false));
            Assert.True(main().FlipX);
            Assert.True(page.Key("OemCloseBrackets", false, false, false, false));
            Assert.Equal(15, main().Rotation);
            Assert.True(page.Key("OemCloseBrackets", false, true, false, false));
            Assert.Equal(105, main().Rotation);
            Assert.True(page.Key("OemOpenBrackets", false, true, false, false));
            Assert.True(page.Key("OemOpenBrackets", false, true, false, false));
            Assert.Equal(-75, main().Rotation);
            var scale = main().Scale;
            Assert.True(page.Key("OemPlus", false, false, false, false));
            Assert.True(main().Scale > scale);
            // Simple mode shows its flip and turn on the stage too, like the browser source.
            Assert.NotEqual(Affine.Identity, page.SimpleMotion);

            Assert.True(page.Key("Z", true, false, false, false));
            Assert.Equal(scale, main().Scale);
            Assert.True(page.Key("Z", true, false, false, false));
            Assert.Equal(15, main().Rotation);
            Assert.True(page.Key("Z", true, false, false, false));
            Assert.Equal(105, main().Rotation);
            Assert.Contains("Undone", page.Message);
            Assert.True(page.Key("Y", true, false, false, false));
            Assert.True(page.Key("Z", true, true, false, false));   // Ctrl+Shift+Z redoes too
            Assert.Equal(-75, main().Rotation);

            // Keys the page does not use pass on, and arrows only move on the stage.
            Assert.False(page.Key("Q", false, false, false, false));
            Assert.False(page.Key("Left", false, false, false, onStage: false));
            var x = main().X;
            Assert.True(page.Key("Left", false, true, false, onStage: true));
            Assert.Equal(x - 10, main().X);
            Assert.Contains(page.PageMenu(), m => m.Header == "Undo");
        }
    }

    [Fact]
    public async Task Dragging_rows_puts_parts_in_folders_where_you_let_go_reorders_them_and_takes_them_back_out()
    {
        var (session, _, ui, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var page = new PngTuberPage(session, ui);
            ui.NextOpenPath = Temp("me.png", Png(400, 400));
            page.PickQuiet.Execute(null);
            page.UseParts.Execute(null);
            ui.NextOpenPath = Temp("Hat.png", Png(100, 50));
            page.AddParts.Execute(null);
            ui.NextOpenPath = Temp("Eyes.png", Png(100, 50));
            page.AddParts.Execute(null);
            page.PartRows.Single(r => r.Name == "Avatar").Pick.Execute(null);
            page.AddGroup.Execute(null);
            string Rows() => string.Join(", ", page.PartRows.Select(r => new string('>', (int)(r.Indent / 18)) + r.Name));
            PngPartRow Row(string name) => page.PartRows.Single(r => r.Name == name);
            var group = page.PartRows.Single(r => r.IsGroup).Name;
            Assert.Equal($"{group}, Eyes, Hat, Avatar", Rows());

            page.DropPart(Row("Hat"), Row(group), "into");
            Assert.Equal($"{group}, >Hat, Eyes, Avatar", Rows());
            page.DropPart(Row("Eyes"), Row(group), "into");
            Assert.Equal($"{group}, >Eyes, >Hat, Avatar", Rows());
            page.DropPart(Row("Hat"), Row("Eyes"), "above");     // reorder inside the folder
            Assert.Equal($"{group}, >Hat, >Eyes, Avatar", Rows());
            page.DropPart(Row("Hat"), Row("Avatar"), "below");   // back out, under everything
            Assert.Equal($"{group}, >Eyes, Avatar, Hat", Rows());
            page.DropPart(Row("Avatar"), Row(group), "above");   // a whole folder's worth of order at the top level
            Assert.Equal($"Avatar, {group}, >Eyes, Hat", Rows());

            // Where a drop lands, as the list shows it: the lower part of a folder row is the top of the folder.
            Assert.Equal("above", PngTuberPage.DropWhere(Row(group), 0.1));
            Assert.Equal("into", PngTuberPage.DropWhere(Row(group), 0.9));
            Assert.Equal("below", PngTuberPage.DropWhere(Row("Hat"), 0.9));
            page.DropPart(Row("Hat"), Row(group), PngTuberPage.DropWhere(Row(group), 0.9));
            Assert.Equal($"Avatar, {group}, >Hat, >Eyes", Rows());   // right under the folder, where you let go

            // Under the list: out of the folder, under everything.
            page.DropPartAtBottom(Row("Hat"));
            Assert.Equal($"Avatar, {group}, >Eyes, Hat", Rows());
            Assert.Equal("Hat", page.PartTitle);
        }
    }

    [Fact]
    public async Task Parts_are_renamed_in_the_list_with_F2_or_a_double_click_and_Esc_keeps_the_old_name()
    {
        var (session, _, ui, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var page = new PngTuberPage(session, ui);
            ui.NextOpenPath = Temp("me.png", Png(400, 400));
            page.PickQuiet.Execute(null);
            page.UseParts.Execute(null);
            ui.NextOpenPath = Temp("Hat.png", Png(100, 50));
            page.AddParts.Execute(null);

            var avatar = page.PartRows.Single(r => r.Name == "Avatar");
            avatar.Rename.Execute(null);                       // what a double-click does
            var row = page.PartRows.Single(r => r.IsRenaming);
            Assert.Equal("Avatar", row.Name);
            Assert.Equal("Avatar", page.PartTitle);           // renaming picks it too
            row.FinishRename("Body");
            Assert.Equal(new[] { "Hat", "Body" }, page.PartRows.Select(r => r.Name));
            Assert.DoesNotContain(page.PartRows, r => r.IsRenaming);

            Assert.True(page.Key("F2", false, false, false, false));
            page.PartRows.Single(r => r.IsRenaming).FinishRename(null);   // Esc
            Assert.Equal("Body", page.PartTitle);

            page.PartRows.Single(r => r.Name == "Hat").Rename.Execute(null);
            page.PartRows.Single(r => r.IsRenaming).FinishRename("Body");  // taken: the old name stays
            Assert.Contains("already a part called Body", page.Message);
            Assert.Contains(page.PartRows, r => r.Name == "Hat");
            Assert.DoesNotContain(page.PartRows, r => r.IsRenaming);
        }
    }

    [Fact]
    public async Task Snap_puts_drags_and_nudges_on_the_grid_and_is_kept_for_next_time()
    {
        var (session, _, ui, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var main = () => session.Host.PngTuber.Avatar.Main();
            var page = new PngTuberPage(session, ui);
            ui.NextOpenPath = Temp("me.png", Png(400, 400));
            page.PickQuiet.Execute(null);
            Assert.False(page.Snap);
            Assert.True(page.Key("G", false, false, false, false));
            Assert.True(page.Snap);
            page.GridSize = 50;

            Assert.True(page.StagePress(400, 400));
            page.StageDrag(437, 412);
            page.EndMove();
            Assert.Equal((450.0, 400.0), (main().X, main().Y));
            page.Nudge(0, 1, big: false);
            Assert.Equal(450, main().Y);
            page.Nudge(1, 0, big: false);
            Assert.Equal(500, main().X);
            main().X = 512; page.Nudge(-1, 0, big: false);
            Assert.Equal(500, main().X);
            page.TurnBy(7);
            Assert.Equal(0, main().Rotation);   // turns go in 15 degree steps

            var again = new PngTuberPage(session, ui);
            Assert.True(again.Snap);
            Assert.Equal(50, again.GridSize);
            Assert.Equal("0,0,50,50", again.GridTile);
        }
    }

    [Fact]
    public async Task Folded_panels_and_the_frame_rate_are_kept()
    {
        var (session, _, ui, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var page = new PngTuberPage(session, ui);
            Assert.False(page.IsFolded("filters"));
            page.SetFolded("filters", true);
            Assert.True(new PngTuberPage(session, ui).IsFolded("filters"));

            Assert.Equal("Smooth", page.FrameRate);
            Assert.Contains("12 fps", page.FrameRateChoices);
            page.FrameRate = "24 fps";
            Assert.Equal(24, session.Host.PngTuber.Avatar.Fps);
            var json = System.Text.Json.JsonSerializer.Serialize(session.Host.PngTuber.Data());
            Assert.Contains("\"fps\":24", json);
        }
    }

    [Fact]
    public async Task Several_motions_add_up_on_the_page_in_the_step_and_in_the_sums()
    {
        var (session, _, ui, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var page = new PngTuberPage(session, ui);
            foreach (var row in page.MotionRows.ToList()) row.Remove.Execute(null);
            page.AddMotionKind("tilt");
            page.AddMotionKind("squash");
            var m = session.Host.PngTuber.Avatar.Main().Motion;
            Assert.Equal("squash, tilt", m.Talk);
            Assert.Equal(["squash", "tilt"], page.MotionRows.Select(r => r.Kind));
            foreach (var row in page.MotionRows.ToList()) row.Remove.Execute(null);
            Assert.Equal("none", m.Talk);
        }

        // Both at once is squash plus tilt.
        var both = new PngPartMotion { Talk = "squash, tilt", Strength = 100 };
        var q = PngAnimate.Motion(both, 0.3, talk: 1);
        var squash = PngAnimate.Motion(new PngPartMotion { Talk = "squash", Strength = 100 }, 0.3, 1);
        var tilt = PngAnimate.Motion(new PngPartMotion { Talk = "tilt", Strength = 100 }, 0.3, 1);
        Assert.Equal(tilt.Turn, q.Turn, 6);
        Assert.Equal(squash.Sx, q.Sx, 6);
        Assert.NotEqual(0, q.Turn);
        Assert.Equal(new[] { "float", "sway" }, PngPartMotion.Kinds("Float, none, sway"));
    }
}
