using System.Text;
using System.Text.Json;
using Cuetra.Core.Activity;
using Cuetra.Core.Hosting;
using Cuetra.Core.Overlays;
using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

/// <summary>Canvases: overlays made of layers, saved in UserData/Canvases and served as one browser source each.</summary>
public class CanvasTests
{
    static string Body(ShowHost host, string path) => Encoding.UTF8.GetString(host.Overlay.Route($"GET {path} HTTP/1.1").Body);
    static string Status(ShowHost host, string path) => host.Overlay.Route($"GET {path} HTTP/1.1").Status;

    [Fact]
    public void A_canvas_is_saved_with_its_layers_and_comes_back_after_a_restart()
    {
        using var d = new TempUserData();
        var log = new ActivityLog(null);
        var store = new CanvasStore(d.Paths.Canvases, log);
        var c = store.New("Gameplay", 1280, 720);
        c.Layers.Add(new CanvasLayer { Name = "Title", Kind = CanvasKinds.Text, Text = "Hello", X = 10, Y = 20, Rotation = 370, Opacity = 3 });
        c.Layers.Add(new CanvasLayer { Name = "Box", Kind = CanvasKinds.Shape, Shape = "ellipse", Fill = "#00FF00" });
        Assert.Null(store.Save(c));

        var again = new CanvasStore(d.Paths.Canvases, log).Find(c.Id)!;
        Assert.Equal("Gameplay", again.Name);
        Assert.Equal((1280, 720), (again.Width, again.Height));
        Assert.Equal(["Title", "Box"], again.Layers.Select(l => l.Name));
        Assert.Equal(10, again.Layers[0].Rotation, 3);      // turned all the way round and 10 more
        Assert.Equal(1, again.Layers[0].Opacity);
        Assert.Equal("ellipse", again.Layers[1].Shape);
        Assert.True(File.Exists(Path.Combine(d.Paths.Canvases, c.Id, CanvasStore.FileName)));
    }

    [Fact]
    public void Many_canvases_can_be_made_copied_and_deleted_into_backups()
    {
        using var d = new TempUserData();
        var log = new ActivityLog(null);
        var deleted = Path.Combine(d.Paths.Root, "Deleted");
        var store = new CanvasStore(d.Paths.Canvases, log, deleted);
        var a = store.New("Just chatting");
        var b = store.New("BRB");
        var picture = Path.Combine(d.Paths.Root, "cat.png");
        File.WriteAllBytes(picture, [1, 2, 3]);
        a.Layers.Add(new CanvasLayer { Kind = CanvasKinds.Picture, File = store.AddMedia(a.Id, picture) });
        store.Save(a);

        var copy = store.Duplicate(a.Id);
        Assert.Equal("Just chatting copy", copy.Name);
        Assert.True(File.Exists(store.MediaFile(copy.Id, copy.Layers[0].File)));
        Assert.Equal(["BRB", "Just chatting", "Just chatting copy"], store.All.Select(c => c.Name));

        var into = store.Delete(b.Id);
        Assert.NotNull(into);
        Assert.True(File.Exists(Path.Combine(into!, CanvasStore.FileName)));
        Assert.Equal(2, store.All.Count);
    }

    [Fact]
    public void Media_is_copied_into_the_canvas_and_the_same_file_is_not_copied_twice()
    {
        using var d = new TempUserData();
        var store = new CanvasStore(d.Paths.Canvases, new ActivityLog(null));
        var c = store.New("Main");
        var one = Path.Combine(d.Paths.Root, "My Alert!.gif");
        File.WriteAllBytes(one, [1, 2, 3]);
        Assert.Equal("media/My-Alert.gif", store.AddMedia(c.Id, one));
        Assert.Equal("media/My-Alert.gif", store.AddMedia(c.Id, one));
        var other = Path.Combine(d.Paths.Root, "sub", "My Alert!.gif");
        Directory.CreateDirectory(Path.GetDirectoryName(other)!);
        File.WriteAllBytes(other, [9, 9]);
        Assert.Equal("media/My-Alert-2.gif", store.AddMedia(c.Id, other));
        File.Delete(one);
        Assert.NotNull(store.MediaFile(c.Id, "media/My-Alert.gif"));   // the copy stays when the file it came from goes
        Assert.Null(store.MediaFile(c.Id, "media/../canvas.json"));
        Assert.Null(store.MediaFile(c.Id, "../canvas.json"));
    }

    [Fact]
    public void A_broken_canvas_file_is_named_in_activity_and_never_saved_over()
    {
        using var d = new TempUserData();
        var log = new ActivityLog(null);
        var store = new CanvasStore(d.Paths.Canvases, log);
        var c = store.New("Main");
        var file = Path.Combine(d.Paths.Canvases, c.Id, CanvasStore.FileName);
        File.WriteAllText(file, "{ not json");

        var again = new CanvasStore(d.Paths.Canvases, log);
        Assert.True(again.IsBroken(c.Id));
        Assert.Contains(log.Snapshot(), e => e.Level == ActivityLevel.Error && e.Message.Contains($"Canvases/{c.Id}/canvas.json"));
        Assert.NotNull(again.Save(again.Find(c.Id)!));
        Assert.Equal("{ not json", File.ReadAllText(file));
    }

    [Fact]
    public async Task The_browser_source_serves_the_page_its_layers_its_media_and_code_and_text_fills_in_variables()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var c = host.Canvases.New("Main");
        var gif = Path.Combine(d.Paths.Root, "sparkles.gif");
        File.WriteAllBytes(gif, [71, 73, 70]);
        var project = Path.Combine(d.Paths.Root, "project");
        Directory.CreateDirectory(project);
        File.WriteAllText(Path.Combine(project, "index.html"), "<p>mine</p>");
        File.WriteAllText(Path.Combine(d.Paths.Root, "secret.txt"), "no");
        host.Variables.SetGlobal("lastFollower", "Priya");
        c.Layers.Add(new CanvasLayer { Id = "t1", Kind = CanvasKinds.Text, Text = "Latest: %lastFollower%" });
        c.Layers.Add(new CanvasLayer { Id = "g1", Kind = CanvasKinds.Picture, File = host.Canvases.AddMedia(c.Id, gif), FlipX = true, Rotation = -4 });
        c.Layers.Add(new CanvasLayer { Id = "c1", Kind = CanvasKinds.Code, Html = "<b>hi</b>", Css = "b{color:red}", Js = "Cuetra.on('follow', () => {});</script><script>alert(1)" });
        c.Layers.Add(new CanvasLayer { Id = "f1", Kind = CanvasKinds.Folder, Folder = project });
        c.Layers.Add(new CanvasLayer { Id = "p1", Kind = CanvasKinds.Page, Url = "javascript:alert(1)" });
        host.Canvases.Save(c);

        Assert.Contains("cuetraCanvas", Body(host, $"/canvas/{c.Id}"));
        Assert.StartsWith("404", Status(host, "/canvas/nope"));

        using var json = JsonDocument.Parse(Body(host, $"/canvas/{c.Id}.json"));
        var layers = json.RootElement.GetProperty("layers");
        Assert.Equal(1920, json.RootElement.GetProperty("w").GetInt32());
        Assert.Equal("Latest: Priya", layers[0].GetProperty("text").GetString());
        Assert.Equal($"/canvas/{c.Id}/media/sparkles.gif", layers[1].GetProperty("src").GetString());
        Assert.True(layers[1].GetProperty("fx").GetBoolean());
        Assert.Equal(-4, layers[1].GetProperty("rot").GetDouble());
        Assert.Equal(JsonValueKind.Null, layers[4].GetProperty("src").ValueKind);   // only http and https pages

        Assert.Equal([71, 73, 70], host.Overlay.Route($"GET /canvas/{c.Id}/media/sparkles.gif HTTP/1.1").Body);
        var code = Body(host, layers[2].GetProperty("src").GetString()!);
        Assert.Contains("<b>hi</b>", code);
        Assert.Contains("/cuetra.js", code);
        Assert.DoesNotContain("</script><script>alert", code);   // a script can not close its own tag
        Assert.Equal("<p>mine</p>", Body(host, layers[3].GetProperty("src").GetString()!));
        Assert.StartsWith("404", Status(host, $"/canvas/{c.Id}/folder/f1/../secret.txt"));

        // A variable changes: the text and the mark the page compares both change.
        var rev = json.RootElement.GetProperty("rev").GetString();
        host.Variables.SetGlobal("lastFollower", "Bo");
        using var after = JsonDocument.Parse(Body(host, $"/canvas/{c.Id}.json"));
        Assert.Equal("Latest: Bo", after.RootElement.GetProperty("layers")[0].GetProperty("text").GetString());
        Assert.NotEqual(rev, after.RootElement.GetProperty("rev").GetString());
    }

    [Fact]
    public async Task A_picture_from_an_address_follows_its_variable_and_a_variable_change_wakes_the_browser_source()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var c = host.Canvases.New("Music");
        var file = Path.Combine(d.Paths.Root, "frame.png");
        File.WriteAllBytes(file, [1, 2, 3]);
        c.Layers.Add(new CanvasLayer { Id = "cover", Kind = CanvasKinds.Picture, Url = "%spotifyCover%" });
        c.Layers.Add(new CanvasLayer { Id = "file", Kind = CanvasKinds.Picture, File = host.Canvases.AddMedia(c.Id, file), Url = "https://example.com/x.png" });
        c.Layers.Add(new CanvasLayer { Id = "bad", Kind = CanvasKinds.Picture, Url = "file:///C:/secret.png" });
        host.Canvases.Save(c);

        // Nothing playing yet: no picture rather than a broken one, and the empty variable is named once.
        host.Variables.SetGlobal("spotifyCover", "", remembered: false);
        string? Src(int i) { using var j = JsonDocument.Parse(Body(host, $"/canvas/{c.Id}.json")); var v = j.RootElement.GetProperty("layers")[i].GetProperty("src"); return v.ValueKind == JsonValueKind.Null ? null : v.GetString(); }
        Assert.Null(Src(0));
        Assert.Equal($"/canvas/{c.Id}/media/frame.png", Src(1));   // a file wins over an address
        Assert.Null(Src(2));                                        // only web pictures

        // A new song: the browser source waiting at /live wakes at once, and the cover is the new one.
        var version = host.Canvases.Live.Version;
        var woke = host.Canvases.Live.WaitAsync(version, TimeSpan.FromSeconds(20), CancellationToken.None);
        host.Variables.SetGlobal("spotifyCover", "https://i.scdn.co/image/abc", remembered: false);
        Assert.Same(woke, await Task.WhenAny(woke, Task.Delay(Wait.Long)));
        Assert.Equal("https://i.scdn.co/image/abc", Src(0));

        Assert.True(CanvasStore.IsPictureAddress("%spotifyCover%"));
        Assert.True(CanvasStore.IsPictureAddress("https://example.com/a.png"));
        Assert.False(CanvasStore.IsPictureAddress("C:\\a.png"));
    }

    [Fact]
    public async Task An_unknown_variable_in_a_text_layer_is_named_in_activity_once()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var c = host.Canvases.New("Main");
        c.Layers.Add(new CanvasLayer { Kind = CanvasKinds.Text, Text = "%nobody%" });
        host.Canvases.Save(c);
        Body(host, $"/canvas/{c.Id}.json");
        Body(host, $"/canvas/{c.Id}.json");
        Assert.Single(host.Activity.Snapshot(), e => e.Level == ActivityLevel.Warning && e.Message.Contains("%nobody%") && e.Message.Contains("Main"));
    }

    // ------------------------------------------------------------------ the editor

    static async Task<(AppSession Session, ShellViewModel Shell, PresentationTests.FakeShell Ui, TempUserData Data, CanvasesPage Page)> Editor()
    {
        var (session, shell, ui, d) = await PresentationTests.Open();
        var page = new CanvasesPage(session, ui);
        page.NewCanvas.Execute(null);
        return (session, shell, ui, d, page);
    }

    static CanvasLayer Only(CanvasesPage page) => Assert.Single(page.Canvas!.Layers);
    static CanvasHandle Handle(CanvasesPage page, string kind) => page.Handles.Single(h => h.Kind == kind);

    [Fact]
    public async Task Canvases_open_first_in_overlays_and_new_ones_open_in_the_editor()
    {
        var (session, shell, ui, d, page) = await Editor();
        await using (session) using (d)
        {
            var overlays = shell.Nav.Single(n => n.Title == "Overlays");
            Assert.Equal("Canvas", overlays.Children[0].Title);
            Assert.IsType<CanvasesPage>(overlays.Page);

            Assert.True(page.IsEditing);
            Assert.Equal("Canvas 1", page.Title);
            Assert.EndsWith($"/canvas/{page.Canvas!.Id}", page.Url);
            page.CopyUrl.Execute(null);
            Assert.Equal(page.Url, ui.Clipboard);

            page.CanvasName = "Gameplay";
            page.CanvasSize = "1280 x 720";
            page.Back.Execute(null);
            Assert.True(page.IsList);
            page.NewCanvas.Execute(null);
            page.Back.Execute(null);
            Assert.Equal(["Canvas 1", "Gameplay"], page.Canvases.Select(c => c.Name));
            Assert.Equal("1280 x 720 · 0 layers", page.Canvases[1].Detail);

            page.CanvasSize = "nope";   // only while editing; nothing happens on the list
            page.Canvases[1].Open.Execute(null);
            page.CanvasSize = "12 x 99999";
            Assert.Equal("1280 x 720", page.SizeText);
            Assert.Contains("Type a size", page.Message);
        }
    }

    [Fact]
    public async Task Pictures_text_shapes_and_code_are_added_as_layers_and_the_list_shows_the_top_first()
    {
        var (session, _, ui, d, page) = await Editor();
        await using (session) using (d)
        {
            var gif = Path.Combine(d.Paths.Root, "party.gif");
            // A 64 x 32 GIF: the picture starts at its own size.
            File.WriteAllBytes(gif, [71, 73, 70, 56, 57, 97, 64, 0, 32, 0, 0, 0, 0]);
            ui.NextOpenPath = gif;
            page.AddPicture.Execute(null);
            var pic = page.Canvas!.Layers[0];
            Assert.Equal((CanvasKinds.Picture, 64.0, 32.0), (pic.Kind, pic.W, pic.H));
            Assert.Equal("media/party.gif", pic.File);
            Assert.Equal(1920 / 2 - 32, pic.X);

            page.AddText.Execute(null);
            page.AddShape.Execute(null);
            page.AddCode.Execute(null);
            page.AddFile(Path.Combine(d.Paths.Root, "notes.txt"));
            Assert.Contains("not a picture", page.Message);

            Assert.Equal(["Your code", "Shape", "Text", "party"], page.Layers.Select(r => r.Name));
            Assert.Equal("Your code", page.SelectedRow!.Name);
            Assert.Contains("Cuetra.on('follow'", page.Js);
            Assert.Equal(4, session.Host.Canvases.Find(page.Canvas.Id)!.Layers.Count);   // saved as it goes
        }
    }

    [Fact]
    public async Task Dragging_moves_a_layer_snaps_it_to_the_middle_and_undoes_as_one_step()
    {
        var (session, _, _, d, page) = await Editor();
        await using (session) using (d)
        {
            page.AddShape.Execute(null);   // 400 x 240 in the middle: 760,420
            var l = Only(page);
            Assert.True(page.StagePress(800, 500));
            page.StageDrag(850, 520);
            page.StageDrag(903, 547);
            page.StageRelease();
            Assert.Equal((863.0, 467.0), (l.X, l.Y));

            // Near the middle, it lands on it, with a guide while dragging.
            page.Snap = true;
            Assert.True(page.StagePress(900, 500));
            page.StageDrag(900 - 100, 500 - 44);
            Assert.NotEmpty(page.Guides);
            page.StageRelease();
            Assert.Empty(page.Guides);
            Assert.Equal(760, l.X);

            page.Undo();
            Assert.Equal(863, Only(page).X);
            page.Undo();
            Assert.Equal((760.0, 420.0), (Only(page).X, Only(page).Y));
            page.Redo();
            Assert.Equal(863, Only(page).X);

            // Shift keeps a move on one line.
            page.Snap = false;
            Assert.True(page.StagePress(900, 500));
            page.StageDrag(1000, 510, shift: true);
            page.StageRelease();
            Assert.Equal((963.0, 467.0), (Only(page).X, Only(page).Y));

            // Clicking empty canvas picks nothing.
            Assert.False(page.StagePress(10, 10));
            Assert.False(page.HasSelection);
        }
    }

    [Fact]
    public async Task Handles_size_from_the_opposite_side_keep_the_shape_and_turn_in_steps_with_shift()
    {
        var (session, _, _, d, page) = await Editor();
        await using (session) using (d)
        {
            page.AddShape.Execute(null);
            var l = Only(page);
            page.KeepRatio = false;

            // The right side: wider, the left side stays.
            var e = Handle(page, "e");
            Assert.True(page.StagePress(e.X, e.Y));
            page.StageDrag(e.X + 100, e.Y + 50);
            page.StageRelease();
            Assert.Equal((760.0, 420.0, 500.0, 240.0), (l.X, l.Y, l.W, l.H));

            // A corner with Keep shape: the top left stays and it grows in step.
            page.KeepRatio = true;
            var se = Handle(page, "se");
            Assert.True(page.StagePress(se.X, se.Y));
            page.StageDrag(se.X + 500, se.Y + 10);
            page.StageRelease();
            l = Only(page);
            Assert.Equal((760.0, 420.0), (l.X, l.Y));
            Assert.Equal(1000, l.W, 0);
            Assert.Equal(480, l.H, 0);

            // Turn: the dot above, Shift lands on 15° steps.
            var turn = Handle(page, "turn");
            var (cx, cy) = (l.X + l.W / 2, l.Y + l.H / 2);
            Assert.True(page.StagePress(turn.X, turn.Y));
            page.StageDrag(cx + 300, cy - 280, shift: true);
            page.StageRelease();
            Assert.Equal(45, Only(page).Rotation);

            // Sized while turned: the opposite corner stays put on the canvas.
            l = Only(page);
            var before = CanvasesPage.Corners(l)[0];
            page.KeepRatio = false;
            var corner = Handle(page, "se");
            Assert.True(page.StagePress(corner.X, corner.Y));
            page.StageDrag(corner.X + 40, corner.Y + 90);
            page.StageRelease();
            var after = CanvasesPage.Corners(Only(page))[0];
            Assert.Equal(before.X, after.X, 0);
            Assert.Equal(before.Y, after.Y, 0);
            Assert.NotEqual(1000, Only(page).W);
        }
    }

    [Fact]
    public async Task Photoshop_keys_nudge_delete_duplicate_order_flip_hide_and_lock()
    {
        var (session, _, _, d, page) = await Editor();
        await using (session) using (d)
        {
            page.AddShape.Execute(null);
            page.AddText.Execute(null);
            var text = page.Selected!;
            Assert.True(page.Key("Right", false, false, false));
            Assert.True(page.Key("Down", false, true, false));
            Assert.Equal((text.X, text.Y), (page.Selected!.X, page.Selected.Y));
            Assert.Equal(1920 / 2 - 320 + 1, page.Selected.X);
            Assert.Equal(1080 / 2 - 60 + 10, page.Selected.Y);
            page.Undo();   // nudges one after another undo as one
            Assert.Equal(1920 / 2 - 320, page.Selected!.X);

            Assert.True(page.Key("OemOpenBrackets", true, false, false));   // Ctrl+[: down a layer
            Assert.Equal(["Shape", "Text"], page.Layers.Select(r => r.Name));
            Assert.True(page.Key("OemCloseBrackets", true, true, false));   // Ctrl+Shift+]: to the top
            Assert.Equal(["Text", "Shape"], page.Layers.Select(r => r.Name));

            Assert.True(page.Key("H", false, true, false));
            Assert.True(page.Selected!.FlipX);
            Assert.True(page.Key("V", false, true, false));
            Assert.True(page.Selected!.FlipY);

            Assert.True(page.Key("J", true, false, false));
            Assert.Equal("Text copy", page.Selected!.Name);
            Assert.True(page.Key("Delete", false, false, false));
            Assert.Equal(2, page.Canvas!.Layers.Count);

            Assert.True(page.Key("T", false, false, false));
            Assert.Equal("text", page.Tool);
            Assert.True(page.Key("V", false, false, false));
            Assert.Equal("select", page.Tool);

            // A locked layer is not picked on the stage; the one under it is.
            page.SelectedRow = page.Layers.Single(r => r.Name == "Text");
            Assert.True(page.Key("Oem2", true, false, false));
            Assert.True(page.Selected!.Locked);
            Assert.Empty(page.Handles);
            Assert.True(page.StagePress(960, 540));
            Assert.Equal("Shape", page.Selected!.Name);

            Assert.True(page.Key("OemComma", true, false, false));
            Assert.True(page.Selected!.Hidden);
            Assert.Contains("\"hidden\":true", page.StageJson);
            Assert.True(page.Key("Escape", false, false, false));
            Assert.False(page.HasSelection);
            Assert.False(page.Key("Q", false, false, false));
        }
    }

    [Fact]
    public async Task The_text_and_shape_tools_place_new_layers_where_you_click_and_drag()
    {
        var (session, _, _, d, page) = await Editor();
        await using (session) using (d)
        {
            page.Tool = "text";
            Assert.False(page.StagePress(400, 300));
            Assert.Equal((80.0, 240.0), (Only(page).X, Only(page).Y));
            Assert.Equal("select", page.Tool);

            page.Tool = "shape";
            Assert.True(page.StagePress(1000, 600));
            page.StageDrag(1100, 650);
            page.StageDrag(1300, 700, shift: true);
            page.StageRelease();
            var shape = page.Selected!;
            Assert.Equal((CanvasKinds.Shape, 1000.0, 600.0, 300.0, 300.0), (shape.Kind, shape.X, shape.Y, shape.W, shape.H));
            Assert.Equal("select", page.Tool);
            page.Undo();
            Assert.Single(page.Canvas!.Layers);
        }
    }

    [Fact]
    public async Task Picture_link_adds_a_picture_that_follows_a_variable_and_its_address_can_change()
    {
        var (session, _, ui, d, page) = await Editor();
        await using (session) using (d)
        {
            ui.Answers.Enqueue(dlg => { var p = (PromptDialog)dlg; p.Text = "%spotifyCover%"; p.Ok.Execute(null); });
            page.AddPictureLink.Execute(null);
            var layer = Only(page);
            Assert.Equal((CanvasKinds.Picture, "%spotifyCover%", "spotifyCover", "cover"), (layer.Kind, layer.Url, layer.Name, layer.Fit));
            Assert.True(page.IsPicture);
            Assert.False(page.HasMediaFile);
            Assert.Equal("%spotifyCover%", page.PictureUrl);

            page.PictureUrl = "C:\\cover.png";
            Assert.Equal("%spotifyCover%", Only(page).Url);
            Assert.Contains("%spotifyCover%", page.Message);
            page.PictureUrl = "https://example.com/logo.png";
            Assert.Equal("https://example.com/logo.png", Only(page).Url);
            page.PictureUrl = "";
            Assert.Null(Only(page).Url);
        }
    }

    [Fact]
    public async Task The_inspector_changes_the_picked_layer_and_text_shows_what_its_variables_hold()
    {
        var (session, _, _, d, page) = await Editor();
        await using (session) using (d)
        {
            page.AddText.Execute(null);
            session.Host.Variables.SetGlobal("hype", "level 3");
            page.LayerText = "H";
            page.LayerText = "Hy";
            page.LayerText = "Hype is %hype% %oops%";
            Assert.Equal("Shows: Hype is level 3 %oops%", page.TextPreview);
            Assert.Contains("%oops%", page.TextProblem);
            page.Undo();   // the typing was one step
            Assert.Equal("Your text", page.LayerText);

            page.TextColor.Hex = "#00ff00";
            Assert.Equal("#00FF00", page.Selected!.Color);
            page.LayerOpacity = 40;
            Assert.Equal(0.4, page.Selected!.Opacity, 3);
            page.KeepRatio = true;
            page.LayerW = 1280;   // 640 x 120 doubles, from its middle
            Assert.Equal((1280.0, 240.0), (page.Selected!.W, page.Selected.H));
            Assert.Equal(960, page.Selected.X + page.Selected.W / 2, 0);
            page.BlendIndex = 2;
            Assert.Equal("screen", page.Selected!.Blend);
            page.LayerRotation = 200;
            Assert.Equal(-160, page.Selected!.Rotation);
            page.Align.Execute("right");
            Assert.Equal(1920, CanvasesPage.Corners(page.Selected!).Max(c => c.X), 0);
            page.FillCanvas.Execute(null);
            Assert.Equal((0.0, 0.0, 1920.0, 1080.0, 0.0), (page.Selected!.X, page.Selected.Y, page.Selected.W, page.Selected.H, page.Selected.Rotation));

            var saved = session.Host.Canvases.Find(page.Canvas!.Id)!.Layers[0];
            Assert.Equal(("screen", "#00FF00"), (saved.Blend, saved.Color));
        }
    }

    [Fact]
    public async Task Layers_copy_to_another_canvas_with_their_files_and_reorder_by_dragging_in_the_list()
    {
        var (session, _, ui, d, page) = await Editor();
        await using (session) using (d)
        {
            var png = Path.Combine(d.Paths.Root, "logo.png");
            File.WriteAllBytes(png, [137, 80, 78, 71]);
            page.AddFile(png);
            page.AddText.Execute(null);
            var first = page.Canvas!.Id;

            page.SelectedRow = page.Layers.Single(r => r.Name == "logo");
            Assert.True(page.Key("C", true, false, false));
            page.Back.Execute(null);
            page.NewCanvas.Execute(null);
            Assert.True(page.Key("V", true, false, false));
            var pasted = Only(page);
            Assert.Equal("media/logo.png", pasted.File);
            Assert.NotNull(session.Host.Canvases.MediaFile(page.Canvas!.Id, pasted.File));
            Assert.NotEqual(first, page.Canvas.Id);

            page.Back.Execute(null);
            page.Canvases.Single(c => c.Canvas.Id == first).Open.Execute(null);
            Assert.Equal(["Text", "logo"], page.Layers.Select(r => r.Name));
            page.Drop(page.Layers[1], page.Layers[0], DropPlace.Before);
            Assert.Equal(["logo", "Text"], page.Layers.Select(r => r.Name));
            Assert.Equal("logo", page.Canvas!.Layers[^1].Name);   // the top of the list is the top of the canvas
        }
    }

    [Fact]
    public async Task Deleting_a_canvas_asks_first()
    {
        var (session, _, ui, d, page) = await Editor();
        await using (session) using (d)
        {
            page.Back.Execute(null);
            page.Canvases[0].Delete.Execute(null);   // cancelled
            Assert.Single(page.Canvases);
            ui.Answers.Enqueue(dialog => dialog.Ok.Execute(null));
            page.Canvases[0].Delete.Execute(null);
            Assert.True(page.HasNone);
        }
    }

    // ------------------------------------------------------------------ crop

    static CanvasLayer AddPicture(CanvasesPage page, Action<CanvasLayer>? more = null)
    {
        var l = new CanvasLayer { Kind = CanvasKinds.Picture, Name = "cam", Url = "https://example.com/cam.png", X = 400, Y = 200, W = 800, H = 400 };
        more?.Invoke(l);
        page.Edit(c => c.Layers.Add(l));
        page.Select(l.Id);
        return Only(page);
    }

    [Fact]
    public async Task Cropping_a_picture_cuts_its_edges_keeps_it_in_place_and_undoes_as_one_step()
    {
        var (session, _, _, d, page) = await Editor();
        await using (session) using (d)
        {
            AddPicture(page);
            Assert.True(page.StageDoubleClick(800, 400));
            Assert.True(page.IsCropping);
            Assert.NotEmpty(page.CropShadePath);

            // The left edge 200 pixels in is a quarter of the picture; the top edge 100 down is a quarter too.
            var w = Handle(page, "w");
            Assert.True(page.StagePress(w.X, w.Y));
            page.StageDrag(w.X + 200, w.Y);
            page.StageRelease();
            page.CropTop = 25;
            Assert.Equal(25, page.CropLeft);
            Assert.Equal(400, Only(page).X);   // nothing changes until Done

            Assert.True(page.Key("Return", false, false, false));
            Assert.False(page.IsCropping);
            Assert.Equal("", page.CropShadePath);
            var l = Only(page);
            Assert.Equal((600.0, 300.0, 600.0, 300.0), (l.X, l.Y, l.W, l.H));
            Assert.Equal((0.25, 0.25, 0.0, 0.0), (l.CropL, l.CropT, l.CropR, l.CropB));
            Assert.True(page.IsCropped);
            Assert.Contains("\"crop\":[0.25,0.25,0,0]", session.Host.Canvases.Json(page.Canvas!));

            // It is saved with the canvas.
            var saved = session.Host.Canvases.Find(page.Canvas!.Id)!.Layers.Single();
            Assert.Equal(0.25, saved.CropL);

            // Moving the kept part inside the picture: the layer moves with it, the picture stays put.
            page.StartCropping.Execute(null);
            Assert.Equal(25, page.CropLeft);
            Assert.True(page.StagePress(900, 450));
            page.StageDrag(800, 450);   // 100 pixels left, an eighth of the picture
            page.StageRelease();
            Assert.Equal((12.5, 12.5), (page.CropLeft, page.CropRight));
            Assert.True(page.Key("Escape", false, false, false));   // Esc leaves it as it was
            Assert.Equal((600.0, 0.25), (Only(page).X, Only(page).CropL));

            // A click outside the picture is Done.
            page.StartCropping.Execute(null);
            page.CropRight = 50;
            Assert.False(page.StagePress(10, 10));
            Assert.False(page.IsCropping);
            Assert.Equal((600.0, 200.0), (Only(page).X, Only(page).W));

            page.Undo();
            Assert.Equal((600.0, 600.0, 0.0), (Only(page).X, Only(page).W, Only(page).CropR));
            page.Undo();
            Assert.Equal((400.0, 800.0, 0.0), (Only(page).X, Only(page).W, Only(page).CropL));
            Assert.False(Only(page).IsCropped);
        }
    }

    [Fact]
    public async Task A_crop_stays_the_same_share_when_the_layer_is_resized_and_reset_brings_the_whole_picture_back()
    {
        var (session, _, _, d, page) = await Editor();
        await using (session) using (d)
        {
            AddPicture(page, l => { l.Rotation = 30; l.FlipX = true; });
            page.StartCropping.Execute(null);
            page.CropLeft = 10;     // as you see it: a flipped picture's left is its file's right
            page.CropBottom = 20;
            page.CropDone.Execute(null);
            var l = Only(page);
            Assert.Equal((0.0, 0.1, 0.2), (l.CropL, l.CropR, l.CropB));
            Assert.Equal((720.0, 320.0), (l.W, l.H));

            // Bigger: the crop is a share of the picture, so it still cuts the same part.
            page.LayerW = 1440;
            Assert.Equal(0.1, Only(page).CropR);

            // Reopening shows the same sides, and Reset crop puts the whole picture where it shows now.
            page.StartCropping.Execute(null);
            Assert.Equal((10.0, 20.0), (page.CropLeft, page.CropBottom));
            page.CropCancel.Execute(null);
            var before = Corners(Only(page));
            page.ResetCrop.Execute(null);
            l = Only(page);
            Assert.False(l.IsCropped);
            Assert.Equal(1600, l.W, 1);
            Assert.Equal(800, l.H, 1);   // Keep shape made it twice as tall too
            // Only the left and bottom were cut, so the top right corner as you see it stays where it was.
            var after = Corners(l);
            Assert.Equal(before[1].X, after[1].X, 1);
            Assert.Equal(before[1].Y, after[1].Y, 1);
        }
    }

    static (double X, double Y)[] Corners(CanvasLayer l) => CanvasesPage.Corners(l);

    [Fact]
    public async Task Only_pictures_videos_pages_and_widgets_crop_and_a_bad_crop_in_a_file_is_put_right()
    {
        var (session, _, _, d, page) = await Editor();
        await using (session) using (d)
        {
            page.AddText.Execute(null);
            Assert.False(page.CanCrop);
            Assert.False(page.StageDoubleClick(960, 540));
            Assert.False(page.IsCropping);
            Assert.DoesNotContain("\"crop\":[", session.Host.Canvases.Json(page.Canvas!));

            var c = session.Host.Canvases.New("Odd");
            c.Layers.Add(new CanvasLayer { Kind = CanvasKinds.Video, CropL = 0.8, CropR = 0.8, CropT = double.NaN, CropB = -1 });
            session.Host.Canvases.Save(c);
            var back = session.Host.Canvases.Find(c.Id)!.Layers.Single();
            Assert.True(back.CropL + back.CropR <= 1 - CanvasLayer.CropKeeps + 1e-9);
            Assert.Equal((0.0, 0.0), (back.CropT, back.CropB));
            Assert.Contains("l.crop", CanvasPage.Html);
        }
    }

    // ------------------------------------------------------------------ masks

    [Fact]
    public async Task A_mask_is_picked_in_the_inspector_saved_and_sent_to_the_page()
    {
        var (session, _, _, d, page) = await Editor();
        await using (session) using (d)
        {
            AddPicture(page);
            Assert.True(page.IsMaskable);
            Assert.Equal("None", page.MaskTitles[page.MaskIndex]);
            Assert.False(page.HasMask);

            page.MaskIndex = page.MaskTitles.ToList().IndexOf("Rounded box");
            Assert.True(page.HasMask);
            Assert.True(page.MaskIsRounded);
            page.MaskSoft = 12;
            page.MaskRound = 60;
            page.MaskInvert = true;
            var l = Only(page);
            Assert.Equal((CanvasMasks.Rounded, 12.0, 60.0, true), (l.Mask, l.MaskSoft, l.MaskRound, l.MaskInvert));
            Assert.Contains("\"mask\":{\"k\":\"rounded\",\"soft\":12,\"inv\":true,\"round\":60,\"src\":null}", session.Host.Canvases.Json(page.Canvas!));
            Assert.Equal(CanvasMasks.Rounded, session.Host.Canvases.Find(page.Canvas!.Id)!.Layers.Single().Mask);

            page.MaskIndex = 0;
            Assert.Null(Only(page).Mask);
            Assert.Contains("\"mask\":null", session.Host.Canvases.Json(page.Canvas!));
            page.Undo();
            Assert.Equal(CanvasMasks.Rounded, Only(page).Mask);

            // A sound shows nothing, so it takes no mask.
            page.Edit(c => c.Layers.Add(new CanvasLayer { Kind = CanvasKinds.Sound, Name = "ding" }));
            page.Select(page.Canvas!.Layers[^1].Id);
            Assert.False(page.IsMaskable);
            Assert.Contains("mask(el, l, p)", CanvasPage.Html);
        }
    }

    [Fact]
    public async Task A_picture_mask_keeps_its_picture_with_the_canvas_and_pasting_elsewhere_copies_it()
    {
        var (session, _, ui, d, page) = await Editor();
        await using (session) using (d)
        {
            AddPicture(page);
            var first = page.Canvas!.Id;
            ui.NextOpenPath = null;
            page.MaskIndex = page.MaskTitles.ToList().IndexOf("Picture");
            Assert.True(page.MaskIsPicture);
            Assert.Contains("Choose a picture", page.MaskNote);
            Assert.Contains("\"mask\":null", session.Host.Canvases.Json(page.Canvas!));   // nothing to mask with yet

            var ring = Path.Combine(d.Paths.Root, "ring.png");
            File.WriteAllBytes(ring, [137, 80, 78, 71]);
            ui.NextOpenPath = ring;
            page.ChooseMaskPicture.Execute(null);
            Assert.Equal("ring.png", page.MaskFileName);
            Assert.Null(page.MaskNote);
            Assert.Contains($"\"src\":\"/canvas/{first}/media/ring.png\"", session.Host.Canvases.Json(page.Canvas!));

            Assert.True(page.Key("C", true, false, false));
            page.Back.Execute(null);
            page.NewCanvas.Execute(null);
            Assert.True(page.Key("V", true, false, false));
            var pasted = Only(page);
            Assert.Equal("media/ring.png", pasted.MaskFile);
            Assert.NotNull(session.Host.Canvases.MediaFile(page.Canvas!.Id, pasted.MaskFile));
        }
    }

    [Fact]
    public async Task Layer_below_says_what_it_fills_and_a_bad_mask_in_a_file_is_dropped()
    {
        var (session, _, _, d, page) = await Editor();
        await using (session) using (d)
        {
            AddPicture(page);
            page.MaskIndex = page.MaskTitles.ToList().IndexOf("Layer below");
            Assert.Contains("Nothing is under this layer", page.MaskNote);

            page.Edit(c => c.Layers.Insert(0, new CanvasLayer { Kind = CanvasKinds.Text, Name = "Title", Text = "LIVE" }));
            Assert.Equal("Shows only inside Title.", page.MaskNote);
            page.Edit(c => c.Layers.Insert(1, new CanvasLayer { Kind = CanvasKinds.Video, Name = "Clip" }));
            Assert.Contains("Clip's box", page.MaskNote);

            var c = session.Host.Canvases.New("Odd");
            c.Layers.Add(new CanvasLayer { Kind = CanvasKinds.Picture, Mask = "triangle", MaskSoft = double.NaN, MaskRound = -5 });
            session.Host.Canvases.Save(c);
            var back = session.Host.Canvases.Find(c.Id)!.Layers.Single();
            Assert.Null(back.Mask);
            Assert.Equal((0.0, 0.0), (back.MaskSoft, back.MaskRound));
        }
    }

    // ------------------------------------------------------------------ pen tool

    [Fact]
    public async Task The_pen_draws_an_open_line_and_a_closed_shape_as_path_layers()
    {
        var (session, _, _, d, page) = await Editor();
        await using (session) using (d)
        {
            Assert.True(page.Key("P", false, false, false));
            Assert.Equal("pen", page.Tool);
            Assert.Equal("Cross", page.StageCursor);

            // A corner, a curve pulled out by dragging, another corner. Enter finishes it open.
            Assert.True(page.StagePress(100, 500)); page.StageRelease();
            Assert.True(page.IsDrawingPath);
            Assert.True(page.StagePress(300, 300)); page.StageDrag(350, 300); page.StageRelease();
            Assert.True(page.StagePress(500, 500)); page.StageRelease();
            Assert.NotEmpty(page.PenPath);
            Assert.Equal(3, page.Handles.Count(h => h.Kind.StartsWith('p')));
            Assert.True(page.Key("Return", false, false, false));

            Assert.False(page.IsDrawingPath);
            Assert.Equal("select", page.Tool);
            Assert.Equal("", page.PenPath);
            var l = Only(page);
            Assert.Equal(CanvasKinds.Path, l.Kind);
            Assert.True(page.IsPath);
            Assert.False(l.Closed);
            Assert.Equal((100.0, 300.0, 400.0, 200.0), (l.X, l.Y, l.W, l.H));
            Assert.Equal((0.0, 1.0), (l.Points![0].X, l.Points[0].Y));
            Assert.Equal((0.5, 0.0, 0.625, 0.375), (l.Points[1].X, l.Points[1].Y, l.Points[1].OX, l.Points[1].IX));
            Assert.Equal(6, l.BorderWidth);
            Assert.Contains("\"pts\":[[0,1,0,1,0,1],[0.5,0,0.375,0,0.625,0],[1,1,1,1,1,1]]", session.Host.Canvases.Json(page.Canvas!));
            Assert.Single(session.Host.Canvases.Find(page.Canvas!.Id)!.Layers.Single().Points!.Where(p => p.X == 1));

            page.Undo();
            Assert.Empty(page.Canvas!.Layers);
            page.Redo();

            // Backspace takes a point back; clicking the first point closes the shape, filled.
            page.Tool = "pen";
            page.StagePress(1000, 100); page.StageRelease();
            page.StagePress(1200, 100); page.StageRelease();
            page.StagePress(9999, 9999); page.StageRelease();
            Assert.True(page.Key("Back", false, false, false));
            page.StagePress(1100, 300); page.StageRelease();
            Assert.False(page.StagePress(1001, 101));
            var shape = page.Canvas!.Layers[^1];
            Assert.True(shape.Closed && shape.Filled);
            Assert.Equal(3, shape.Points!.Count);
            Assert.Equal((1000.0, 100.0, 200.0, 200.0), (shape.X, shape.Y, shape.W, shape.H));

            // One click and Esc makes nothing.
            page.Tool = "pen";
            page.StagePress(50, 50); page.StageRelease();
            Assert.True(page.Key("Escape", false, false, false));
            Assert.Equal(2, page.Canvas!.Layers.Count);
            Assert.Contains("drawPath(el, l, p)", CanvasPage.Html);
        }
    }

    static CanvasLayer AddTriangle(CanvasesPage page)
    {
        var l = new CanvasLayer
        {
            Kind = CanvasKinds.Path, Name = "tri", X = 100, Y = 100, W = 200, H = 200, Closed = true, Filled = true,
            Points = [CanvasPoint.Corner(0.5, 0), CanvasPoint.Corner(1, 1), CanvasPoint.Corner(0, 1)],
        };
        page.Edit(c => c.Layers.Add(l));
        page.Select(l.Id);
        return Only(page);
    }

    [Fact]
    public async Task Editing_points_moves_them_refits_the_box_and_undoes_as_one_step()
    {
        var (session, _, _, d, page) = await Editor();
        await using (session) using (d)
        {
            AddTriangle(page);
            Assert.True(page.StageDoubleClick(200, 250));
            Assert.True(page.IsEditingPoints);
            Assert.Equal(3, page.Handles.Count(h => h.Kind.StartsWith('p')));

            // The top point dragged 100 up: the box grows up, the other points stay where they are on the canvas.
            var top = Handle(page, "p0");
            Assert.True(page.StagePress(top.X, top.Y));
            page.StageDrag(top.X, top.Y - 100);
            page.StageRelease();
            var l = Only(page);
            Assert.Equal((100.0, 0.0, 200.0, 300.0), (l.X, l.Y, l.W, l.H));
            Assert.Equal(1, l.Points![1].Y, 6);
            Assert.Equal(0, l.Points[0].Y, 6);
            page.Undo();
            Assert.Equal((100.0, 200.0), (Only(page).Y, Only(page).H));
            Assert.False(page.IsEditingPoints);

            // Double-click a point makes it smooth with handles; again makes it sharp.
            page.EditPoints.Execute(null);
            var right = Handle(page, "p1");
            Assert.True(page.StageDoubleClick(right.X, right.Y));
            Assert.Contains(page.Handles, h => h.Kind == "o1");
            Assert.True(page.StageDoubleClick(Handle(page, "p1").X, Handle(page, "p1").Y));
            Assert.DoesNotContain(page.Handles, h => h.Kind == "o1");

            // Delete takes the picked point away, but a path keeps two.
            var p2 = Handle(page, "p2");
            page.StagePress(p2.X, p2.Y); page.StageRelease();
            Assert.True(page.Key("Delete", false, false, false));
            Assert.Equal(2, Only(page).Points!.Count);
            var p1 = Handle(page, "p1");
            page.StagePress(p1.X, p1.Y); page.StageRelease();
            page.Key("Delete", false, false, false);
            Assert.Equal(2, Only(page).Points!.Count);
            Assert.Contains("two points", page.Message);

            Assert.True(page.Key("Escape", false, false, false));
            Assert.False(page.IsEditingPoints);
            Assert.True(page.HasSelection);   // Esc ends editing points; it does not drop the layer
        }
    }

    [Fact]
    public async Task Draw_on_is_a_key_only_paths_have_and_bad_points_in_a_file_are_dropped()
    {
        var (session, _, _, d, page) = await Editor();
        await using (session) using (d)
        {
            AddTriangle(page);
            page.LayerDraw = 40;
            Assert.Equal(0.4, Only(page).Draw);
            Assert.Contains("\"draw\":0.4", session.Host.Canvases.Json(page.Canvas!));
            page.EndsIndex = 1;
            Assert.Equal("square", Only(page).Ends);
            page.PathFilled = false;
            Assert.False(Only(page).Filled);

            Assert.Contains(CanvasProps.Draw, CanvasProps.For(CanvasKinds.Path));
            Assert.DoesNotContain(CanvasProps.Draw, CanvasProps.For(CanvasKinds.Picture));
            Assert.Equal("Draw on", CanvasProps.Title(CanvasProps.Draw));

            // A copy of a layer has its own points.
            var copy = Only(page).Copy();
            copy.Points![0].X = 0.9;
            Assert.Equal(0.5, Only(page).Points![0].X);

            var c = session.Host.Canvases.New("Odd");
            c.Layers.Add(new CanvasLayer { Kind = CanvasKinds.Path, Ends = "wobbly", Draw = 7, Points = [CanvasPoint.Corner(0, 0), new CanvasPoint { X = double.NaN }] });
            session.Host.Canvases.Save(c);
            var back = session.Host.Canvases.Find(c.Id)!.Layers.Single();
            Assert.Single(back.Points!);
            Assert.Equal(("round", 1.0), (back.Ends, back.Draw));
        }
    }
    // ------------------------------------------------------------------ folders and picking several

    static CanvasLayer AddBox(CanvasesPage page, string name, double x, double y, double w = 100, double h = 100)
    {
        var l = new CanvasLayer { Kind = CanvasKinds.Shape, Name = name, X = x, Y = y, W = w, H = h };
        page.Edit(c => c.Layers.Add(l));
        return page.Canvas!.Layers.Single(x => x.Id == l.Id);
    }

    [Fact]
    public async Task Ctrl_click_picks_several_dragging_moves_them_all_and_ctrl_g_puts_them_in_a_folder()
    {
        var (session, _, _, d, page) = await Editor();
        await using (session) using (d)
        {
            var a = AddBox(page, "a", 100, 100);
            var b = AddBox(page, "b", 400, 300);
            var c = AddBox(page, "c", 1000, 800);

            // Click a, Ctrl+click b: both picked, and dragging one moves both.
            page.StagePress(150, 150); page.StageRelease();
            Assert.False(page.StagePress(450, 350, add: true));
            Assert.Equal(2, page.PickedCount);
            Assert.NotNull(page.PickedText);
            Assert.True(page.Layers.Single(r => r.Id == b.Id).IsPicked);
            Assert.True(page.StagePress(450, 350)); page.StageDrag(500, 370); page.StageRelease();
            Assert.Equal((150.0, 120.0, 450.0, 320.0), (a.X, a.Y, b.X, b.Y));
            Assert.Equal(1000.0, c.X);
            page.Undo();
            Assert.Equal((100.0, 400.0), (page.Canvas!.Layers[0].X, page.Canvas.Layers[1].X));

            // Ctrl+G: a folder around a and b, above them, picked; one undo takes it away.
            page.Select(a.Id); page.TogglePick(b.Id);
            Assert.True(page.Key("G", true, false, false));
            var folder = page.Selected!;
            Assert.Equal(CanvasKinds.Group, folder.Kind);
            Assert.Equal("Folder", folder.Name);
            Assert.True(page.IsGroup);
            Assert.Equal("2 layers inside", page.FolderText);
            Assert.Equal(new[] { "a", "b", "Folder", "c" }, page.Canvas!.Layers.Select(l => l.Name));
            Assert.Equal((100.0, 100.0, 400.0, 300.0), (folder.X, folder.Y, folder.W, folder.H));
            Assert.Equal(new[] { "c", "Folder", "b", "a" }, page.Layers.Select(r => r.Name));
            Assert.True(page.Layers.Single(r => r.Name == "b").IsInFolder);
            Assert.True(page.Layers.Single(r => r.Name == "Folder").IsGroup);
            var saved = session.Host.Canvases.Find(page.Canvas.Id)!;
            Assert.Equal(2, saved.Layers.Count(l => l.Group == folder.Id));
            Assert.Contains($"\"group\":\"{folder.Id}\"", session.Host.Canvases.Json(page.Canvas));
            page.Undo();
            Assert.DoesNotContain(page.Canvas!.Layers, l => l.Kind == CanvasKinds.Group || l.Group is not null);
            page.Redo();

            // A click on a layer in the folder picks the folder; a double-click picks the layer.
            page.Select(null);
            page.StagePress(450, 350); page.StageRelease();
            Assert.Equal(CanvasKinds.Group, page.Selected!.Kind);
            Assert.True(page.StageDoubleClick(450, 350));
            Assert.Equal("b", page.Selected!.Name);

            // Closing the folder hides its rows; the row says how many are inside.
            page.ToggleFolded(folder.Id);
            Assert.Equal(new[] { "c", "Folder" }, page.Layers.Select(r => r.Name));
            Assert.Equal("2 layers", page.Layers.Single(r => r.Name == "Folder").FoldedText);
            page.ToggleFolded(folder.Id);

            // Ctrl+Shift+G takes them out; they stay where they are and stay picked.
            page.Select(folder.Id);
            Assert.True(page.Key("G", true, true, false));
            Assert.Equal(new[] { "a", "b", "c" }, page.Canvas!.Layers.Select(l => l.Name));
            Assert.Equal(2, page.PickedCount);
            Assert.Equal((100.0, 400.0), (page.Canvas.Layers[0].X, page.Canvas.Layers[1].X));
        }
    }

    [Fact]
    public async Task Moving_sizing_turning_and_flipping_a_folder_carries_what_is_in_it()
    {
        var (session, _, _, d, page) = await Editor();
        await using (session) using (d)
        {
            AddBox(page, "a", 100, 100);
            AddBox(page, "b", 300, 300);
            page.Select(page.Canvas!.Layers[0].Id); page.TogglePick(page.Canvas.Layers[1].Id);
            page.GroupPicked();
            var folder = page.Selected!;
            Assert.Equal((100.0, 100.0, 300.0, 300.0), (folder.X, folder.Y, folder.W, folder.H));
            CanvasLayer L(string n) => page.Canvas!.Layers.Single(l => l.Name == n);

            // A drag on the stage moves the folder and both layers, as one undo.
            Assert.True(page.StagePress(150, 150)); page.StageDrag(200, 150); page.StageDrag(250, 150); page.StageRelease();
            Assert.Equal((200.0, 400.0), (L("a").X, L("b").X));
            Assert.Equal(200.0, page.Selected!.X);
            page.Undo();
            Assert.Equal((100.0, 300.0), (L("a").X, L("b").X));

            // Twice as wide: the layers stretch and keep their spots in it.
            page.Select(folder.Id);
            page.KeepRatio = false;
            page.LayerW = 600;
            Assert.Equal((-50.0, 200.0, 350.0, 200.0), (L("a").X, L("a").W, L("b").X, L("b").W));
            Assert.Equal((-50.0, 600.0), (page.Selected!.X, page.Selected.W));
            page.Undo();

            // A half turn: they trade places and turn with it; the folder itself stays straight.
            page.Select(folder.Id);
            page.LayerRotation = 180;
            Assert.Equal((300.0, 300.0, 180.0), (L("a").X, L("a").Y, L("a").Rotation));
            Assert.Equal(0.0, page.Selected!.Rotation);
            page.Undo();

            // Flip across: mirrored inside the folder, each one flipped.
            page.Select(folder.Id);
            page.LayerFlipX = true;
            Assert.Equal((300.0, true, 100.0), (L("a").X, L("a").FlipX, L("b").X));
            Assert.False(page.Selected!.FlipX);

            // Fading or hiding the folder is the folder's own; its layers keep theirs.
            page.LayerOpacity = 50;
            page.LayerHidden = true;
            Assert.Equal((0.5, true), (page.Selected!.Opacity, page.Selected.Hidden));
            Assert.Equal((1.0, false), (L("a").Opacity, L("a").Hidden));
            // A hidden folder's layers can not be clicked on the stage.
            page.Select(null);
            Assert.False(page.StagePress(150, 150));
            Assert.Contains("kind === 'group'", CanvasPage.Html);
        }
    }

    [Fact]
    public async Task A_folder_deletes_duplicates_copies_and_takes_dropped_layers_as_a_whole()
    {
        var (session, _, _, d, page) = await Editor();
        await using (session) using (d)
        {
            AddBox(page, "a", 100, 100);
            AddBox(page, "b", 300, 300);
            AddBox(page, "loose", 900, 100);
            page.Select(page.Canvas!.Layers[0].Id); page.TogglePick(page.Canvas.Layers[1].Id);
            page.GroupPicked();
            var folder = page.Selected!;

            // A row dropped on the folder goes in it, at the top; the box grows to fit.
            page.Drop(page.Layers.Single(r => r.Name == "loose"), page.Layers.Single(r => r.Id == folder.Id), DropPlace.Into);
            Assert.Equal(new[] { "a", "b", "loose", "Folder" }, page.Canvas!.Layers.Select(l => l.Name));
            Assert.Equal(folder.Id, page.Canvas.Layers[2].Group);
            Assert.Equal(900.0, page.Canvas.Layers[^1].W);
            // Dropped beside a layer with no folder, it leaves the folder.
            page.Edit(c => c.Layers.Add(new CanvasLayer { Kind = CanvasKinds.Shape, Name = "top", X = 0, Y = 0, W = 10, H = 10 }));
            page.Drop(page.Layers.Single(r => r.Name == "loose"), page.Layers.Single(r => r.Name == "top"), DropPlace.Before);
            Assert.Equal(new[] { "a", "b", "Folder", "top", "loose" }, page.Canvas!.Layers.Select(l => l.Name));
            Assert.Null(page.Canvas.Layers[^1].Group);

            // Up and down move the folder with what is in it.
            page.Select(folder.Id);
            page.Arrange(1);
            Assert.Equal(new[] { "top", "a", "b", "Folder", "loose" }, page.Canvas!.Layers.Select(l => l.Name));

            // Duplicate copies the folder and its layers, with new ids.
            page.DuplicateLayer(folder.Id);
            var copy = page.Selected!;
            Assert.Equal("Folder copy", copy.Name);
            Assert.Equal(2, page.Canvas!.Layers.Count(l => l.Group == copy.Id));
            Assert.Equal(2, page.Canvas.Layers.Count(l => l.Group == folder.Id));
            Assert.Equal(120.0, page.Canvas.Layers.First(l => l.Group == copy.Id).X);

            // Copy and paste on another canvas brings the folder with its layers.
            page.Select(folder.Id);
            Assert.True(page.Key("C", true, false, false));
            page.NewCanvas.Execute(null);
            Assert.True(page.Key("V", true, false, false));
            Assert.Equal(new[] { "a", "b", "Folder" }, page.Canvas!.Layers.Select(l => l.Name));
            Assert.Equal(page.Canvas.Layers[2].Id, page.Canvas.Layers[0].Group);
            Assert.NotEqual(folder.Id, page.Canvas.Layers[2].Id);

            // Deleting a folder takes its layers too; one undo brings all back.
            page.Select(page.Canvas.Layers[2].Id);
            page.DeleteLayer();
            Assert.Empty(page.Canvas!.Layers);
            page.Undo();
            Assert.Equal(3, page.Canvas!.Layers.Count);

            // Several picked: Delete takes them all.
            page.Select(page.Canvas.Layers[0].Id);
            page.Select(page.Canvas.Layers[0].Id); page.TogglePick(page.Canvas.Layers[1].Id);
            page.DeleteLayer();
            Assert.Empty(page.Canvas!.Layers);
        }
    }

    [Fact]
    public async Task Folders_in_a_file_are_put_right_when_read()
    {
        var (session, _, _, d, _) = await Editor();
        await using (session) using (d)
        {
            var c = session.Host.Canvases.New("Odd");
            c.Layers.Add(new CanvasLayer { Id = "a", Kind = CanvasKinds.Shape, X = 0, Y = 0, W = 10, H = 10, Group = "g" });
            c.Layers.Add(new CanvasLayer { Id = "x", Kind = CanvasKinds.Shape, Group = "nowhere" });
            c.Layers.Add(new CanvasLayer { Id = "g", Kind = CanvasKinds.Group, X = 5, Y = 5, W = 1, H = 1, Rotation = 30, FlipX = true });
            c.Layers.Add(new CanvasLayer { Id = "b", Kind = CanvasKinds.Shape, X = 50, Y = 50, W = 10, H = 10, Group = "g" });
            c.Layers.Add(new CanvasLayer { Id = "empty", Kind = CanvasKinds.Group });
            c.Layers.Add(new CanvasLayer { Id = "h", Kind = CanvasKinds.Group, Group = "g" });
            c.Layers.Add(new CanvasLayer { Id = "c", Kind = CanvasKinds.Shape, Group = "h" });
            session.Host.Canvases.Save(c);
            var back = session.Host.Canvases.Find(c.Id)!.Layers;
            // Unknown folders are dropped, a folder in a folder is lifted out, empty folders go,
            // and a folder's layers are put together under it with a box that fits them.
            Assert.Equal(new[] { "x", "a", "b", "g", "c", "h" }, back.Select(l => l.Id));
            Assert.Null(back[0].Group);
            Assert.Null(back.Single(l => l.Id == "h").Group);
            var g = back.Single(l => l.Id == "g");
            Assert.Equal((0.0, 0.0, 60.0, 60.0, 0.0, false), (g.X, g.Y, g.W, g.H, g.Rotation, g.FlipX));
        }
    }
    // ------------------------------------------------------------------ sharing

    [Fact]
    public async Task Share_saves_a_canvas_with_its_files_and_widgets_and_import_brings_it_in_as_a_copy()
    {
        var (session, _, ui, d, page) = await Editor();
        await using (session) using (d)
        {
            var host = session.Host;
            var work = Path.Combine(d.Paths.Root, "work");
            Directory.CreateDirectory(Path.Combine(work, "site", "js"));
            File.WriteAllBytes(Path.Combine(work, "cam.png"), [1, 2, 3, 4]);
            File.WriteAllBytes(Path.Combine(work, "ring.png"), [9, 9]);
            File.WriteAllBytes(Path.Combine(work, "old.png"), [7]);
            File.WriteAllText(Path.Combine(work, "site", "index.html"), "<p>hi</p>");
            File.WriteAllText(Path.Combine(work, "site", "js", "a.js"), "let a = 1;");

            // A widget with its own picture, placed on the canvas.
            var w = host.Widgets.New("Badge");
            w.Type = WidgetTypes.Layers;
            w.Avatar = "my-avatar";
            w.Layers.Add(new CanvasLayer { Kind = CanvasKinds.Picture, Name = "ring", File = host.Widgets.AddMedia(w.Id, Path.Combine(work, "ring.png")) });
            host.Widgets.Save(w);

            var id = page.Canvas!.Id;
            host.Canvases.AddMedia(id, Path.Combine(work, "old.png"));   // left in the folder, not on the canvas
            var cam = host.Canvases.AddMedia(id, Path.Combine(work, "cam.png"));
            page.Edit(c =>
            {
                c.Layers.Add(new CanvasLayer { Kind = CanvasKinds.Picture, Name = "cam", File = cam, W = 400, H = 300 });
                c.Layers.Add(new CanvasLayer { Kind = CanvasKinds.Code, Name = "clock", Html = "<b>12:00</b>" });
                c.Layers.Add(new CanvasLayer { Kind = CanvasKinds.Folder, Name = "site", Folder = Path.Combine(work, "site") });
                c.Layers.Add(new CanvasLayer { Kind = CanvasKinds.Widget, Name = "Badge", Widget = w.Id });
            });
            page.Back.Execute(null);

            // Share... saves one file with what the canvas uses.
            var file = Path.Combine(work, CanvasShare.FileNameFor("Canvas 1"));
            Assert.EndsWith("Canvas 1.cuetra-canvas", file);
            ui.NextSavePath = file;
            page.Canvases.Single().Share.Execute(null);
            Assert.StartsWith("Saved Canvas 1.cuetra-canvas: 1920 x 1080 · 4 layers · 4 files", page.Message);
            Assert.Contains("1 widget", page.Message);
            Assert.Contains("2 code layers", page.Message);
            using (var zip = System.IO.Compression.ZipFile.OpenRead(file))
            {
                var names = zip.Entries.Select(e => e.FullName).Order().ToList();
                Assert.Contains("media/cam.png", names);
                Assert.DoesNotContain("media/old.png", names);
                Assert.Contains($"widgets/{w.Id}/media/ring.png", names);
                Assert.Contains(names, n => n.EndsWith("/js/a.js") && n.StartsWith("folders/"));
                using var r = new StreamReader(zip.GetEntry("share.json")!.Open());
                var json = r.ReadToEnd();
                Assert.DoesNotContain("my-avatar", json);
            }

            // Import shows what is in it and warns about the code; Cancel brings nothing in.
            page.ImportFile(file);
            var ask = Assert.IsType<CanvasImportDialog>(ui.Dialogs[^1]);
            Assert.Equal("Import Canvas 1?", ask.Title);
            Assert.Equal("Import as a copy", ask.OkText);
            Assert.StartsWith("1920 x 1080 · 4 layers · 4 files (", ask.Summary);
            Assert.EndsWith("· 1 widget", ask.Summary);
            Assert.StartsWith("It has 2 code layers.", ask.CodeWarning);
            Assert.Contains("never in the file", ask.Note);
            Assert.Single(host.Canvases.All);

            // Import as a copy: a new canvas with its own name and a new widget; nothing already there changes.
            ui.Answers.Enqueue(x => x.Ok.Execute(null));
            page.ImportFile(file);
            Assert.Equal(2, host.Canvases.All.Count);
            Assert.Equal(2, host.Widgets.All.Count);
            Assert.Equal("Imported Canvas 1 2 as a copy, with 1 new widget.", page.Message);
            var copy = host.Canvases.All.Single(c => c.Id != id);
            Assert.Equal("Canvas 1 2", copy.Name);
            Assert.Equal(new byte[] { 1, 2, 3, 4 }, File.ReadAllBytes(host.Canvases.MediaFile(copy.Id, "media/cam.png")!));
            Assert.False(File.Exists(Path.Combine(host.Canvases.MediaFolderOf(copy.Id), "old.png")));
            var site = copy.Layers.Single(l => l.Kind == CanvasKinds.Folder).Folder!;
            Assert.StartsWith(host.Canvases.FolderOf(copy.Id), site);
            Assert.Equal("let a = 1;", File.ReadAllText(Path.Combine(site, "js", "a.js")));
            var newWidget = host.Widgets.All.Single(x => x.Id != w.Id);
            Assert.Equal("Badge 2", newWidget.Name);
            Assert.Null(newWidget.Avatar);
            Assert.Equal(newWidget.Id, copy.Layers.Single(l => l.Kind == CanvasKinds.Widget).Widget);
            Assert.Equal(new byte[] { 9, 9 }, File.ReadAllBytes(host.Widgets.MediaFile(newWidget.Id, "media/ring.png")!));
            Assert.Equal(w.Id, host.Canvases.Find(id)!.Layers.Single(l => l.Kind == CanvasKinds.Widget).Widget);

            // A widget shares on its own and comes back as a widget.
            var wfile = Path.Combine(work, "badge.cuetra-canvas");
            ui.NextSavePath = wfile;
            page.Widgets.Single(x => x.Widget.Id == w.Id).Share.Execute(null);
            ui.Answers.Enqueue(x => x.Ok.Execute(null));
            page.ImportFile(wfile);
            Assert.Equal("Widget · 1920 x 1080 · 1 layer · 1 file (1 KB)", ((CanvasImportDialog)ui.Dialogs[^1]).Summary);
            Assert.Equal(3, host.Widgets.All.Count);
            Assert.True(page.ShowWidgets);
        }
    }

    [Fact]
    public async Task A_damaged_or_hostile_canvas_file_is_refused_and_never_writes_outside_its_folder()
    {
        var (session, _, ui, d, page) = await Editor();
        await using (session) using (d)
        {
            var host = session.Host;
            var work = Path.Combine(d.Paths.Root, "work");
            Directory.CreateDirectory(work);

            var junk = Path.Combine(work, "junk.cuetra-canvas");
            File.WriteAllText(junk, "not a zip");
            page.ImportFile(junk);
            Assert.Equal("junk.cuetra-canvas is not a Cuetra canvas file, or it is damaged.", page.Message);

            string Zip(string name, Action<System.IO.Compression.ZipArchive> fill)
            {
                var path = Path.Combine(work, name);
                using var zip = System.IO.Compression.ZipFile.Open(path, System.IO.Compression.ZipArchiveMode.Create);
                fill(zip);
                return path;
            }
            void Entry(System.IO.Compression.ZipArchive zip, string name, string text)
            {
                using var w = new StreamWriter(zip.CreateEntry(name).Open());
                w.Write(text);
            }

            page.ImportFile(Zip("empty.cuetra-canvas", z => Entry(z, "readme.txt", "hi")));
            Assert.Equal("This is not a Cuetra canvas file: it has no share.json.", page.Message);

            page.ImportFile(Zip("new.cuetra-canvas", z => Entry(z, "share.json", "{\"format\":\"cuetra-canvas\",\"version\":9,\"kind\":\"canvas\",\"canvas\":{\"name\":\"X\"}}")));
            Assert.Equal("This canvas file was made by a newer Cuetra. Update Cuetra to import it.", page.Message);

            // Names that try to climb out of the folder are skipped; the rest comes in.
            var bad = Zip("bad.cuetra-canvas", z =>
            {
                Entry(z, "share.json", "{\"format\":\"cuetra-canvas\",\"version\":1,\"kind\":\"canvas\",\"canvas\":{\"name\":\"Odd\",\"width\":1280,\"height\":720,"
                    + "\"layers\":[{\"id\":\"f\",\"kind\":\"folder\",\"name\":\"site\",\"folder\":\"C:\\\\Windows\"},{\"id\":\"w\",\"kind\":\"widget\",\"widget\":\"gone\"}]}}");
                Entry(z, "media/../../evil.txt", "x");
                Entry(z, "media/ok.png", "png");
                Entry(z, "folders/f/../../../evil2.txt", "x");
                Entry(z, "folders/f/index.html", "<p>ok</p>");
            });
            ui.Answers.Enqueue(x => x.Ok.Execute(null));
            page.ImportFile(bad);
            var odd = host.Canvases.All.Single(c => c.Name == "Odd");
            Assert.Equal((1280, 720), (odd.Width, odd.Height));
            Assert.True(File.Exists(Path.Combine(host.Canvases.MediaFolderOf(odd.Id), "ok.png")));
            Assert.Empty(Directory.GetFiles(d.Paths.Root, "evil*.txt", SearchOption.AllDirectories));
            Assert.Empty(Directory.GetFiles(work, "evil*.txt", SearchOption.AllDirectories));
            var folder = odd.Layers.Single(l => l.Kind == CanvasKinds.Folder).Folder!;
            Assert.StartsWith(host.Canvases.FolderOf(odd.Id), folder);
            Assert.Null(odd.Layers.Single(l => l.Kind == CanvasKinds.Widget).Widget);
        }
    }
    [Fact]
    public async Task New_canvas_opens_the_editor_after_coming_back_from_the_png_tuber()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var page = shell.Canvases;
            page.OpenPngTuber();
            Assert.True(page.IsEditorOpen);
            page.Back.Execute(null);
            Assert.True(page.IsList);
            page.ShowCanvases = true;
            Assert.True(page.HasNone);
            page.NewCanvas.Execute(null);
            Assert.Null(page.Message);
            Assert.True(page.IsEditing);
            Assert.False(page.IsList);
            Assert.False(page.IsWidget);
            page.CanvasName = "TEST";
            page.Back.Execute(null);
            Assert.True(page.IsList);
            Assert.False(page.HasNone);
            Assert.Equal("TEST", Assert.Single(page.Canvases).Name);
            // Going to the PNG Tuber and back again keeps the list right.
            page.Canvases[0].Open.Execute(null);
            page.OpenPngTuber();
            page.Back.Execute(null);
            page.ShowCanvases = true;
            Assert.False(page.HasNone);
            Assert.Single(page.Canvases);
        }
    }

    [Fact]
    public async Task Overlays_holds_only_canvas_and_widgets_and_each_shows_its_own_list()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var overlays = shell.Find("Overlays");
            Assert.Equal(["Canvas", "Widgets"], overlays.Children.Select(n => n.Title));
            Assert.DoesNotContain(shell.Places.SelectMany(p => p.Children.Prepend(p)), n => n.Title is "Workspace" or "Themes");

            shell.Go(shell.Find("Widgets"));
            Assert.True(shell.Canvases.ShowWidgets);
            Assert.Equal("Widgets", shell.Current.Title);
            shell.Go(shell.Find("Canvas"));
            Assert.True(shell.Canvases.ShowCanvases);
            Assert.Equal("Canvas", shell.Current.Title);

            // A canvas open on Canvas closes when Widgets is picked, so each item shows what it says.
            shell.Canvases.NewCanvas.Execute(null);
            Assert.True(shell.Canvases.IsEditing);
            shell.Go(shell.Find("Widgets"));
            Assert.True(shell.Canvases.IsList);
            Assert.True(shell.Canvases.ShowWidgets);
        }
    }

    [Fact]
    public async Task Your_own_pages_open_in_the_canvas_builder_on_a_canvas_they_fill()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var library = shell.Overlays.Library;
            var entry = library.New("Scoreboard", "<html><body>Score</body></html>");
            var page = shell.Canvases;
            shell.Go(shell.Find("Canvas"));
            // A new show has example.html too.
            var card = Assert.Single(page.OwnPages, p => p.Name == "Scoreboard");

            card.Open.Execute(null);
            Assert.True(page.IsEditing);
            Assert.False(page.IsWidget);
            Assert.Equal("Scoreboard", page.CanvasName);
            var c = page.Canvas!;
            var layer = Assert.Single(c.Layers);
            Assert.Equal(CanvasKinds.Folder, layer.Kind);
            Assert.Equal((0d, 0d, (double)c.Width, (double)c.Height), (layer.X, layer.Y, layer.W, layer.H));
            Assert.Equal(Path.GetFullPath(library.FullPathOf(entry)), Path.GetFullPath(Path.Combine(layer.Folder!, layer.Start)));

            // Opening it again goes back to the same canvas, not a second one.
            page.Back.Execute(null);
            page.OwnPages.Single(p => p.Name == "Scoreboard").Open.Execute(null);
            Assert.Equal(c.Id, page.Canvas!.Id);
            page.Back.Execute(null);
            Assert.Single(page.Canvases);

            // Test and console still opens for the page, inside Canvas, and Back returns to the list.
            page.OwnPages.Single(p => p.Name == "Scoreboard").Test.Execute(null);
            Assert.True(page.IsWorkspaceOpen);
            Assert.False(page.IsList);
            Assert.Equal("Scoreboard", shell.Overlays.PageTitle);
            page.Back.Execute(null);
            Assert.True(page.IsList);
        }
    }

    [Fact]
    public async Task A_page_that_shares_files_with_the_pages_beside_it_still_loads_them_on_its_canvas()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            // Like the Gearworks pages: Kit/Combat/combat.html loads ../shared/js/bridge.js.
            var library = shell.Overlays.Library;
            var kit = Path.Combine(library.Folder, "Kit");
            Directory.CreateDirectory(Path.Combine(kit, "Combat"));
            Directory.CreateDirectory(Path.Combine(kit, "shared", "js"));
            var html = Path.Combine(kit, "Combat", "combat.html");
            File.WriteAllText(html, "<script src=\"../shared/js/bridge.js\"></script>");
            File.WriteAllText(Path.Combine(kit, "shared", "js", "bridge.js"), "// bridge");
            var entry = Assert.Single(library.AddFiles([html]));
            Assert.Equal((kit, "Combat/combat.html"), library.ProjectFolder(entry));

            var page = shell.Canvases;
            shell.Go(shell.Find("Canvas"));
            page.OwnPages.Single(p => p.Name == entry.Name).Open.Execute(null);
            var c = page.Canvas!;
            var layer = Assert.Single(c.Layers);
            Assert.Equal(Path.GetFullPath(kit), Path.GetFullPath(layer.Folder!));
            Assert.Equal("Combat/combat.html", layer.Start);
            // The page and the file one folder up both load, and nothing outside the kit does.
            Assert.Contains("bridge.js", Body(session.Host, $"/canvas/{c.Id}/folder/{layer.Id}/Combat/combat.html"));
            Assert.Equal("// bridge", Body(session.Host, $"/canvas/{c.Id}/folder/{layer.Id}/shared/js/bridge.js"));
            Assert.StartsWith("404", Status(session.Host, $"/canvas/{c.Id}/folder/{layer.Id}/../_overlays.json"));
            page.Back.Execute(null);

            // A canvas made before this served only the page's own folder. Opening the page again fixes it.
            var old = session.Host.Canvases.Find(c.Id)!;
            old.Layers[0].Folder = Path.Combine(kit, "Combat");
            old.Layers[0].Start = "combat.html";
            Assert.Null(session.Host.Canvases.Save(old));
            Assert.StartsWith("404", Status(session.Host, $"/canvas/{c.Id}/folder/{layer.Id}/shared/js/bridge.js"));
            page.OwnPages.Single(p => p.Name == entry.Name).Open.Execute(null);
            Assert.Equal(c.Id, page.Canvas!.Id);
            Assert.Equal("// bridge", Body(session.Host, $"/canvas/{c.Id}/folder/{layer.Id}/shared/js/bridge.js"));

            // A page right in Overlays, with no folder of its own, keeps its own folder.
            var plain = library.New("Plain", "<p>plain</p>");
            Assert.Equal((Path.GetFullPath(library.Folder).TrimEnd('\\'), Path.GetFileName(library.FullPathOf(plain))),
                (library.ProjectFolder(plain).Folder.TrimEnd('\\'), library.ProjectFolder(plain).Start));
        }
    }

    [Fact]
    public async Task Themes_live_on_widgets_and_cuetras_own_overlays_pick_theirs_on_the_card()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var page = shell.Canvases;
            Assert.NotNull(page.Themes);
            Assert.True(page.Themes!.Embedded);
            shell.Go(shell.Find("Widgets"));
            page.WidgetTab = 1;
            Assert.True(page.ShowThemes);
            page.WidgetTab = 0;
            Assert.True(page.ShowWidgetCards);

            page.OpenSource("chat");
            page.Back.Execute(null);
            var chat = Assert.Single(page.Widgets, w => w.Widget.Type == "chat");
            Assert.True(chat.HasTheme);
            Assert.Equal("Chat", chat.Theme!.Title);
            Assert.All(page.Widgets.Where(w => w.Widget.Type is not ("chat" or "alerts" or "credits" or "captions" or "goal" or "timer" or "leaderboard")), w => Assert.False(w.HasTheme));
        }
    }

    [Fact]
    public async Task Right_clicking_a_layer_offers_delete_and_it_deletes_that_layer()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var page = shell.Canvases;
            page.NewCanvas.Execute(null);
            page.AddText.Execute(null);
            page.AddText.Execute(null);
            Assert.Equal(2, page.Layers.Count);
            var row = page.Layers[1];
            var menu = row.BuildMenu();
            // Right-click picks the layer it was on.
            Assert.True(row.IsSelected);
            var delete = Assert.Single(menu, m => m.Header?.StartsWith("Delete") == true);
            delete.Command!.Execute(null);
            Assert.Single(page.Layers);
            Assert.DoesNotContain(page.Canvas!.Layers, l => l.Id == row.Id);
            // The page menu has it too, for the layer picked on the stage.
            Assert.Contains(page.PageMenu(), m => m.Header?.StartsWith("Delete") == true);
        }
    }
}
