using System.Text.Json;
using Cuetra.Core.Activity;
using Cuetra.Core.Hosting;
using Cuetra.Core.PngTuber;
using Cuetra.Core.Recipes;
using Cuetra.Presentation;
using Xunit;

namespace Cuetra.Core.Tests;

/// <summary>PNG Tuber slice 4: parts, their place on the canvas, their pictures, steps for them, and the canvas size.</summary>
public class PngTuberPartsTests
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

    static void Near(double want, double got) => Assert.True(Math.Abs(want - got) < 0.05, $"wanted {want}, got {got}");
    static void Near((double X, double Y) want, (double X, double Y) got) { Near(want.X, got.X); Near(want.Y, got.Y); }

    [Fact]
    public void A_flipped_picture_stays_in_the_middle_of_its_part_in_the_browser_source()
    {
        // Each picture gets: translate(pictureX, pictureY) scale(flip) translate(-50%, -50%), turning around its
        // transform origin. Around the picture's middle (the browser's default), a flipped picture lands a whole
        // picture width to the right: in OBS a flipped avatar sat off the canvas. Around its top left it lands right.
        const double w = 676, h = 676, px = 0, py = 0;
        (double X, double Y) Middle(double originX, double originY, double flip)
        {
            // The picture's middle, run through origin, translate(-50%), scale, translate(picture), origin back.
            var (x, y) = (w / 2 - originX, h / 2 - originY);
            (x, y) = (x - w / 2, y - h / 2);
            (x, y) = (x * flip, y);
            (x, y) = (x + px, y + py);
            return (x + originX, y + originY);
        }
        Assert.Equal((w, 0.0), Middle(w / 2, h / 2, -1));   // the bug: off by its own width
        Assert.Equal((0.0, 0.0), Middle(0, 0, -1));
        Assert.Equal((0.0, 0.0), Middle(0, 0, 1));

        var rule = System.Text.RegularExpressions.Regex.Match(PngTuberSource.Html, @"\.part > img \{[^}]*\}").Value;
        Assert.Contains("transform-origin: 0 0", rule);
        Assert.Contains("translate(-50%, -50%)", PngTuberSource.Html);
    }

    [Fact]
    public void A_part_inside_a_turned_group_moves_turns_and_regroups_where_it_looks()
    {
        var a = new PngAvatar { Mode = PngAvatar.PartsMode };
        var head = new PngPart { Id = "head", Name = "Head", IsGroup = true, X = 400, Y = 300, Rotation = 90, Scale = 2 };
        var mouth = new PngPart { Id = "mouth", Name = "Mouth", X = 10, Y = 0 };
        head.Parts.Add(mouth);
        a.Parts.Add(head);

        // Turned 90 degrees and twice the size: 10 to the right inside the head is 20 down on the canvas.
        Near((400, 320), PngPlace.Pivot(a, mouth));
        PngPlace.MoveBy(a, mouth, 0, 20);   // 20 down on the canvas is 10 along the head's own x
        Near((20, 0), (mouth.X, mouth.Y));

        // The picture's corners: a 10 x 6 picture, turned with the head.
        var corners = PngPlace.Corners(a, mouth, 10, 6);
        Near((406, 330), corners[0]);
        Assert.True(PngPlace.Hits(a, mouth, 10, 6, 400, 340));
        Assert.False(PngPlace.Hits(a, mouth, 10, 6, 420, 340));

        // Moving the turning point leaves the picture where it was.
        var before = PngPlace.Corners(a, mouth, 10, 6);
        PngPlace.MovePivotTo(a, mouth, 400, 330);
        Near((400, 330), PngPlace.Pivot(a, mouth));
        var after = PngPlace.Corners(a, mouth, 10, 6);
        for (var i = 0; i < 4; i++) Near(before[i], after[i]);

        // Out of the group to the top: same spot, size and angle on the canvas.
        PngPlace.Regroup(a, mouth, null, a.Parts.Count);
        Assert.Contains(mouth, a.Parts);
        Assert.Empty(head.Parts);
        var top = PngPlace.Corners(a, mouth, 10, 6);
        for (var i = 0; i < 4; i++) Near(before[i], top[i]);
        Near(2, mouth.Scale);
        Near(90, mouth.Rotation);
        Assert.Throws<ArgumentException>(() => PngPlace.Regroup(a, head, head, 0));
    }

    [Fact]
    public void Pictures_only_inside_a_group_still_count_so_the_browser_source_does_not_ask_for_pictures()
    {
        using var d = new TempUserData();
        using var tuber = new PngTuberService(d.Paths.PngTuber, new ActivityLog(), watch: false);
        tuber.SetMode(parts: true);
        Assert.Contains("\"hasPictures\":false", JsonSerializer.Serialize(tuber.Data()));
        // Like a Group on top with the Avatar and Eyes inside it, and no picture on the top part itself.
        var group = tuber.AddPart("Group", group: true)!;
        var (eyes, _) = tuber.AddPartFrom(Temp("Eyes.png", Png(200, 100)));
        Assert.Null(tuber.MovePart(eyes!, group, "into"));
        Assert.Contains("\"hasPictures\":true", JsonSerializer.Serialize(tuber.Data()));
        Assert.Contains("a.hasPictures", PngTuberSource.Html);
    }

    [Fact]
    public void Parts_hide_or_use_the_first_expression_and_can_show_only_in_some()
    {
        var p = new PngPart();
        p.Variants.Add(new PngVariant { Expression = "default", When = PngTuberService.Quiet, File = "q.png" });
        Assert.Equal("q.png", p.Showing("happy", talking: true)!.File);
        p.Missing = PngPart.Hide;
        Assert.Null(p.Showing("happy", talking: false));   // hides in an expression with none of its own
        Assert.Equal("q.png", p.Showing("default", talking: true)!.File);
        p.Missing = PngPart.UseFirst;
        p.OnlyIn.Add("party");
        Assert.Null(p.Showing("default", talking: false));
        Assert.Equal("q.png", p.Showing("party", talking: false)!.File);
        Assert.Null(new PngPart { IsGroup = true, Variants = { new PngVariant { File = "x.png" } } }.Showing("default", false));
    }

    [Fact]
    public async Task Parts_are_added_from_pictures_share_pictures_move_copy_and_delete_with_their_files()
    {
        using var d = new TempUserData();
        var fired = new List<(string Type, Dictionary<string, object?> Data)>();
        using var tuber = new PngTuberService(d.Paths.PngTuber, new ActivityLog(), watch: false)
        {
            Publish = (type, data) => { lock (fired) fired.Add((type, data)); return Task.CompletedTask; },
        };
        tuber.AddPicture(PngTuberService.Quiet, Temp("whole.png", Png(800, 800)));
        tuber.SetMode(parts: true);
        Assert.True(tuber.Avatar.IsParts);
        Assert.Equal("Avatar", tuber.Avatar.Main().Name);   // your two pictures became the first part

        var (mouth, said) = tuber.AddPartFrom(Temp("Mouth.png", Png(800, 800)));
        Assert.NotNull(mouth);
        Assert.Equal("Mouth", mouth!.Name);
        Assert.StartsWith("Added", said);
        Assert.Equal((400.0, 400.0, 1.0), (mouth.X, mouth.Y, mouth.Scale));   // a full-canvas layer lines up as drawn
        var quiet = mouth.For("default", PngTuberService.Quiet)!.File;
        Assert.StartsWith(mouth.Id + "-", quiet);

        // A second mouth kept in the part's own pictures, then used as Talking: the Quiet file stays.
        Assert.Equal("Added a picture to Mouth.", tuber.AddToLibrary(mouth, [Temp("open.png", Png(800, 800))]));
        var open = mouth.Library().Select(p => p.File).Single(f => f != quiet);
        tuber.UsePicture(mouth, "default", PngTuberService.Talking, open);
        tuber.RemovePicture(mouth, "default", PngTuberService.Talking);
        Assert.True(File.Exists(Path.Combine(tuber.AvatarFolder, open)));      // still one of Mouth's pictures
        Assert.Equal(2, mouth.Library().Count());

        // Groups, order and copies.
        var head = tuber.AddPart("Head", group: true)!;
        Assert.Null(tuber.MovePart(mouth, head, "into"));
        Assert.Same(head, tuber.Avatar.ParentOf(mouth));
        Assert.Contains("inside it", tuber.MovePart(head, mouth, "into"));
        var copy = tuber.DuplicatePart(mouth)!;
        Assert.Equal("Mouth 2", copy.Name);
        Assert.NotEqual(quiet, copy.For("default", PngTuberService.Quiet)!.File);   // its own files
        tuber.Nudge(copy, up: false);
        Assert.Equal(new[] { copy, mouth }, head.Parts);
        tuber.MovePart(copy, tuber.Avatar.Main(), "below");
        Assert.Same(copy, tuber.Avatar.Parts[0]);

        // Show and hide on stream, with the trigger and the live data.
        tuber.SetPartShown(head, false, "test");
        Assert.True(tuber.IsHidden(head));
        Assert.Contains($"\"hidden\":[\"{head.Id}\"]", tuber.LiveJson());
        var part = Assert.Single(fired, f => f.Type == PngTuberService.PartType);
        Assert.Equal(("Head", false), ((string)part.Data["pngPart"]!, (bool)part.Data["pngPartShown"]!));
        tuber.SetPartShown(head, false);
        Assert.Single(fired, f => f.Type == PngTuberService.PartType);   // no change, no trigger
        Assert.Equal("Head", tuber.Variable("pngHiddenParts"));

        // The browser source gets every part in parts mode, only the first in simple.
        var data = JsonSerializer.Serialize(tuber.Data());
        Assert.Contains("\"name\":\"Mouth\"", data);
        Assert.Contains("\"group\":true", data);
        tuber.SetMode(parts: false);
        Assert.DoesNotContain("\"name\":\"Head\"", JsonSerializer.Serialize(tuber.Data()));
        tuber.SetMode(parts: true);

        // Deleting the group deletes what is inside and their files.
        var files = mouth.Library().Select(p => Path.Combine(tuber.AvatarFolder, p.File)).ToList();
        tuber.RemovePart(head);
        Assert.Null(tuber.Avatar.FindPart("Mouth"));
        Assert.All(files, f => Assert.False(File.Exists(f)));
        Assert.False(tuber.IsHidden(head));
        await Task.CompletedTask;
    }

    [Fact]
    public void The_canvas_can_be_1920_by_1080_and_parts_keep_their_spot_on_it()
    {
        using var d = new TempUserData();
        using var tuber = new PngTuberService(d.Paths.PngTuber, new ActivityLog(), watch: false);
        tuber.AddPicture(PngTuberService.Quiet, Temp("a.png", Png(400, 400)));
        Assert.Equal((400.0, 400.0), (tuber.Avatar.Main().X, tuber.Avatar.Main().Y));
        Assert.Null(tuber.SetCanvas(1920, 1080));
        Assert.Equal((1920, 1080), (tuber.Avatar.Width, tuber.Avatar.Height));
        Assert.Equal((960.0, 540.0), (tuber.Avatar.Main().X, tuber.Avatar.Main().Y));   // still in the middle
        Assert.Contains("\"width\":1920", JsonSerializer.Serialize(tuber.Data()));
        Assert.Equal("1920x1080", tuber.Variable("pngCanvas"));
        Assert.Contains("100 to 3840", tuber.SetCanvas(5000, 1080));
        Assert.Contains((1920, 1080), PngAvatar.CanvasSizes);
    }

    [Fact]
    public async Task Steps_show_hide_move_and_picture_a_part_and_set_the_canvas_and_mode()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var t = host.PngTuber;
        t.SetMode(true);
        var hat = t.AddPart("Hat")!;
        var pic = Temp("hat.png", Png(100, 80));
        host.Store.Save(new Recipe { Id = "p", Name = "Parts", Steps =
        {
            Make.Step("pngtuber.part-show", ("part", "%which%"), ("show", "hide")),
            Make.Step("log", ("message", "SHOWN=%pngPartShown%")),
            Make.Step("pngtuber.part-place", ("part", "Hat"), ("x", "+20"), ("size", "50"), ("turn", "15")),
            Make.Step("pngtuber.part-picture", ("part", "Hat"), ("when", "neutral"), ("file", pic)),
            Make.Step("pngtuber.setting", ("setting", "canvas size"), ("value", "1920 x 1080")),
            Make.Step("pngtuber.get"),
            Make.Step("log", ("message", "PARTS=%pngPartCount% HIDDEN=%pngHiddenParts% SIZE=%pngPartSize%")),
        } });
        host.Store.Save(new Recipe { Id = "bad", Name = "Bad", Steps = { Make.Step("pngtuber.part-show", ("part", "Cape")) } });
        host.Store.Save(new Recipe { Id = "bad2", Name = "Bad2", Steps = { Make.Step("pngtuber.setting", ("setting", "canvas size"), ("value", "big")) } });
        host.Store.Save(new Recipe { Id = "simple", Name = "Simple", Steps = { Make.Step("pngtuber.setting", ("setting", "mode"), ("value", "simple")) } });
        host.ReloadRecipes();
        var x = hat.X;
        var r = await host.Runtime.RunAsync("p", new Dictionary<string, object?> { ["which"] = "hat" });
        Assert.True(r.Success, r.Error);
        var log = string.Join("\n", host.Activity.Snapshot().Select(e => e.Message));
        Assert.Contains("SHOWN=false", log);
        Assert.Contains("HIDDEN=Hat SIZE=50", log);
        Assert.True(t.IsHidden(hat));
        Assert.Equal((0.5, 15.0), (hat.Scale, hat.Rotation));
        Assert.NotNull(hat.For("default", PngTuberService.Quiet));
        Assert.Equal(1920, t.Avatar.Width);
        Assert.True(hat.X > x);   // moved by 20, then kept its spot on the wider canvas
        Assert.Contains("no part called \"Cape\"", (await host.Runtime.RunAsync("bad")).Error);
        Assert.Contains("like 1920x1080", (await host.Runtime.RunAsync("bad2")).Error);
        Assert.True((await host.Runtime.RunAsync("simple")).Success);
        Assert.False(t.Avatar.IsParts);
        Assert.Contains(Catalog.Triggers, tr => tr.Type == PngTuberService.PartType);
        Assert.Equal(NameList.PngPart, NameLists.Of("pngtuber.part-show", "part"));
    }

    [Fact]
    public async Task The_page_switches_to_parts_lists_them_and_picks_moves_sizes_and_turns_them_on_the_stage()
    {
        var (session, _, ui, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var tuber = session.Host.PngTuber;
            var page = new PngTuberPage(session, ui);
            ui.NextOpenPath = Temp("me.png", Png(400, 400));
            page.PickQuiet.Execute(null);
            page.UseParts.Execute(null);
            Assert.True(page.IsParts);
            Assert.Equal("Avatar", Assert.Single(page.PartRows).Name);

            // Add part: one part per picture, on top, and picked.
            ui.NextOpenPath = Temp("Hat.png", Png(100, 50));
            page.AddParts.Execute(null);
            Assert.Equal(new[] { "Hat", "Avatar" }, page.PartRows.Select(r => r.Name));
            Assert.True(page.PartRows[0].IsPicked);
            Assert.Equal("Hat", page.PartTitle);
            Assert.Equal(2, page.StageParts.Count);
            Assert.Contains("M", page.SelectionPath);

            // A frame where nothing moved leaves the handles alone: rebuilding them every frame made the stage choppy.
            var handlesBefore = page.Handles.ToList();
            page.Animate(1, force: true);
            page.Animate(1.02, force: true);
            Assert.True(handlesBefore.Select((h, i) => ReferenceEquals(h, page.Handles[i])).All(x => x));

            // Click the hat in the middle of the canvas and drag it.
            Assert.True(page.StagePress(400, 400));
            page.StageDrag(430, 380);
            page.EndMove();
            var hat = tuber.Avatar.FindPart("Hat")!;
            Assert.Equal((430.0, 380.0), (hat.X, hat.Y));

            // The corner handle sizes it from its turning point; the dot above turns it.
            var corner = page.Handles.First(h => h.Kind == "size");
            Assert.True(page.StagePress(corner.X, corner.Y));
            page.StageDrag(430 + (corner.X - 430) * 2, 380 + (corner.Y - 380) * 2);
            page.EndMove();
            Assert.Equal(2, hat.Scale, 2);
            var dot = page.Handles.Single(h => h.Kind == "turn");
            Assert.True(page.StagePress(dot.X, dot.Y));
            page.StageDrag(430 + 200, 380);   // straight up to straight right: a quarter turn
            page.EndMove();
            Assert.Equal(90, hat.Rotation, 0);

            // Alt on the ring moves the turning point; the picture stays.
            var before = PngPlace.Corners(tuber.Avatar, hat, 100, 50);
            Assert.True(page.StagePress(430, 380, alt: true));
            page.StageDrag(440, 400);
            page.EndMove();
            Assert.Equal((440.0, 400.0), (hat.X, hat.Y));
            var after = PngPlace.Corners(tuber.Avatar, hat, 100, 50);
            for (var i = 0; i < 4; i++) { Assert.Equal(before[i].X, after[i].X, 1); Assert.Equal(before[i].Y, after[i].Y, 1); }

            // Clicking the avatar picks it; empty canvas picks nothing.
            Assert.True(page.StagePress(250, 250));
            Assert.Equal("Avatar", page.PartTitle);
            Assert.False(page.StagePress(790, 10));

            // A group, and the hat moving with it, keeping its spot.
            page.AddGroup.Execute(null);
            Assert.Equal("Group", page.PartTitle);
            page.PickPart(hat);
            Assert.Contains("Group", page.MovesWithChoices);
            page.MovesWith = "Group";
            Assert.Same(tuber.Avatar.FindPart("Group"), tuber.Avatar.ParentOf(hat));
            Assert.Equal(18, page.PartRows.Single(r => r.Name == "Hat").Indent);
            var moved = PngPlace.Corners(tuber.Avatar, hat, 100, 50);
            Assert.Equal(after[0].X, moved[0].X, 1);

            // The eye hides it on the stage only; Show on stream hides it in OBS.
            page.PartRows.Single(r => r.Name == "Hat").ToggleEye.Execute(null);
            Assert.DoesNotContain(page.StageParts, p => p.Part == hat);
            Assert.False(tuber.IsHidden(hat));
            page.ShownOnStream = false;
            Assert.True(tuber.IsHidden(hat));

            // Hide in expressions with no pictures, and only in some.
            page.HideWhenMissing = true;
            Assert.Equal(PngPart.Hide, hat.Missing);
            page.ShowsInSome = true;
            page.ShowChecks.Single(c => c.Name == "Normal").IsChecked = true;
            Assert.Equal(new[] { "default" }, hat.OnlyIn);
            page.ShowsAlways = true;
            Assert.Empty(hat.OnlyIn);

            // The part's own pictures: add one and use it as Talking.
            ui.NextOpenPath = Temp("hat2.png", Png(100, 50));
            page.AddToLibrary.Execute(null);
            Assert.Equal(2, page.PartPictures.Count);
            page.PartPictures.Single(x => !x.IsUsed).UseAsTalking.Execute(null);
            Assert.NotNull(page.TalkingFile);
            Assert.Equal("2", page.PartRows.Single(r => r.Name == "Hat").PictureTag);

            // Canvas size presets, in both modes.
            Assert.Contains("1920 x 1080", page.CanvasChoices);
            page.CanvasChoice = "1920 x 1080";
            Assert.Equal((1920, 1080), (page.CanvasWidth, page.CanvasHeight));
            Assert.Contains("1920 x 1080", page.Message);
            page.CanvasChoice = PngTuberPage.Custom;
            Assert.True(page.IsCustomCanvas);
            page.CustomWidth = 1000; page.CustomHeight = 600;
            page.ApplyCanvas.Execute(null);
            Assert.Equal("1000 x 600", page.SizeText);

            // Back to Simple asks first, and keeps the parts.
            ui.Answers.Enqueue(dl => dl.Ok.Execute(null));
            page.UseSimple.Execute(null);
            Assert.True(page.IsSimple);
            Assert.Equal(3, tuber.Avatar.AllParts().Count());
            Assert.Empty(page.StageParts);
        }
    }
}
