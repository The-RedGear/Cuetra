using System.Text.Json;
using Cuetra.Core.Activity;
using Cuetra.Core.Hosting;
using Cuetra.Core.Overlays;
using Cuetra.Core.Recipes;
using Cuetra.Core.Recipes.Steps;
using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

/// <summary>The Widgets library: made once, placed on many canvases, changed once for all of them.</summary>
public class CanvasWidgetTests
{
    static CanvasFile Widget(CanvasStore widgets, string name, string type, Action<CanvasFile>? set = null)
    {
        var w = widgets.New(name, 800, 400);
        w.Type = type;
        set?.Invoke(w);
        Assert.Null(widgets.Save(w));
        return widgets.Find(w.Id)!;
    }

    static CanvasLayer Placed(CanvasFile widget) => new() { Kind = CanvasKinds.Widget, Widget = widget.Id, Name = widget.Name, X = 10, Y = 20, W = 400, H = 200 };

    static JsonElement Layer(string json, string id) =>
        JsonDocument.Parse(json).RootElement.GetProperty("layers").EnumerateArray().Single(l => l.GetProperty("id").GetString() == id);

    [Fact]
    public void A_widget_layer_shows_what_the_widget_is_and_follows_it()
    {
        using var d = new TempUserData();
        var log = new ActivityLog(null);
        var widgets = new CanvasStore(d.Paths.Widgets, log, route: "widget");
        var canvases = new CanvasStore(d.Paths.Canvases, log) { Widgets = widgets };
        var alert = Widget(widgets, "Follower alert", WidgetTypes.Layers);
        var chat = Widget(widgets, "Chat", "chat");
        var me = Widget(widgets, "Me", WidgetTypes.PngTuber, w => w.Avatar = "Me, cozy");
        var page = Widget(widgets, "Songs", WidgetTypes.Page);
        var c = canvases.New("Gaming");
        foreach (var w in new[] { alert, chat, me, page }) { var l = Placed(w); l.Id = w.Name[..2].ToLowerInvariant(); c.Layers.Add(l); }
        Assert.Null(canvases.Save(c));

        var json = canvases.Json(c.Id)!;
        Assert.Equal("/widget/" + alert.Id, Layer(json, "fo").GetProperty("src").GetString());
        Assert.Equal("/chat", Layer(json, "ch").GetProperty("src").GetString());
        Assert.Equal("/pngtuber?avatar=Me%2C%20cozy", Layer(json, "me").GetProperty("src").GetString());
        Assert.Equal(JsonValueKind.Null, Layer(json, "so").GetProperty("src").ValueKind);   // no address yet

        // Changing the widget changes every canvas with it.
        page.Url = "https://example.com/songs";
        widgets.Save(page);
        Assert.Equal("https://example.com/songs", Layer(canvases.Json(c.Id)!, "so").GetProperty("src").GetString());
        Assert.Equal(["Gaming"], canvases.UsingWidget(page.Id));
        Assert.Empty(canvases.UsingWidget("nope"));

        // A deleted widget shows nothing, and the canvas keeps its layer.
        widgets.Delete(chat.Id);
        Assert.Equal(JsonValueKind.Null, Layer(canvases.Json(c.Id)!, "ch").GetProperty("src").ValueKind);

        // A copy keeps its type and settings, and a widget's own files are served under /widget/.
        var copy = widgets.Duplicate(me.Id);
        Assert.Equal((WidgetTypes.PngTuber, "Me, cozy"), (copy.Type, copy.Avatar));
        alert.Layers.Add(new CanvasLayer { Id = "pic", Kind = CanvasKinds.Picture, File = "media/a.png" });
        widgets.Save(alert);
        Assert.StartsWith($"/widget/{alert.Id}/media/", Layer(widgets.Json(alert.Id)!, "pic").GetProperty("src").GetString());
        Assert.Equal("Layers", WidgetTypes.Title("something new"));
    }

    [Fact]
    public async Task Widgets_are_browser_sources_too_and_wake_the_canvases_that_show_them()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var alert = Widget(host.Widgets, "Alert", WidgetTypes.Layers);
        var chat = Widget(host.Widgets, "Chat", "chat");
        var c = host.Canvases.New("Gaming");
        c.Layers.Add(Placed(chat));
        host.Canvases.Save(c);
        using var http = new HttpClient { BaseAddress = new Uri(host.Overlay.Url) };

        Assert.Contains("Cuetra canvas", await http.GetStringAsync($"widget/{alert.Id}"));
        var frame = await http.GetStringAsync($"widget/{chat.Id}");
        Assert.Contains("<iframe src=\"/chat\"", frame);
        Assert.Equal(800, JsonDocument.Parse(await http.GetStringAsync($"widget/{alert.Id}.json")).RootElement.GetProperty("w").GetInt32());
        Assert.Contains("widget is not in Cuetra", await (await http.GetAsync("widget/gone")).Content.ReadAsStringAsync());

        // The widget's own page waits for its changes.
        var first = JsonDocument.Parse(await http.GetStringAsync($"widget/{alert.Id}/live?after=-1")).RootElement;
        var waiting = http.GetStringAsync($"widget/{alert.Id}/live?after={first.GetProperty("ver").GetInt64()}");
        await Task.Delay(200);
        Assert.False(waiting.IsCompleted);
        alert.Layers.Add(new CanvasLayer { Id = "t", Kind = CanvasKinds.Text, Text = "New follower" });
        host.Widgets.Save(alert);
        Assert.Single(JsonDocument.Parse(await waiting).RootElement.GetProperty("layers").EnumerateArray());

        // A canvas showing a widget hears when the widget changes.
        var canvasFirst = JsonDocument.Parse(await http.GetStringAsync($"canvas/{c.Id}/live?after=-1")).RootElement;
        var canvasWaiting = http.GetStringAsync($"canvas/{c.Id}/live?after={canvasFirst.GetProperty("ver").GetInt64()}");
        await Task.Delay(200);
        Assert.False(canvasWaiting.IsCompleted);
        chat.Name = "Chat box";
        host.Widgets.Save(chat);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        await canvasWaiting;
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(2));
    }

    [Fact]
    public async Task Canvas_steps_drive_a_widget_by_name_on_every_canvas()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var alert = Widget(host.Widgets, "Follower alert", WidgetTypes.Layers, w =>
        {
            w.Layers.Add(new CanvasLayer { Id = "who", Name = "Who", Kind = CanvasKinds.Text, Text = "?" });
            w.Moves.Add(new CanvasMove { Id = "in", Name = "Slide in", OnOpen = false });
        });
        host.Canvases.New("Gaming");
        host.Store.Save(new Recipe { Id = "r", Name = "Alert", Steps =
        {
            Make.Step("canvas.text", ("canvas", "follower ALERT"), ("layer", "Who"), ("text", "Bob")),
            Make.Step("canvas.play", ("canvas", "Follower alert"), ("move", "Slide in")),
        } });
        host.Store.Save(new Recipe { Id = "bad", Name = "Bad", Steps = { Make.Step("canvas.reset", ("canvas", "Nope")) } });
        host.ReloadRecipes();

        var r = await host.Runtime.RunAsync("r");
        Assert.True(r.Success, r.Error);
        Assert.Equal("Bob", host.Widgets.Live.Layer(alert.Id, "who")!.Text);
        Assert.Single(JsonDocument.Parse(host.Widgets.Json(alert.Id)!).RootElement.GetProperty("plays").EnumerateArray());
        Assert.Contains("the widget Follower alert", string.Join("\n", host.Activity.Snapshot().Select(e => e.Message)));
        Assert.Contains("Yours are Gaming, and widgets Follower alert", (await host.Runtime.RunAsync("bad")).Error);
    }

    // ------------------------------------------------------------------ the editor

    [Fact]
    public async Task The_Widgets_tab_makes_edits_places_and_deletes_widgets()
    {
        var (session, _, ui, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var host = session.Host;
            var page = new CanvasesPage(session, ui);
            string? went = null;
            page.GoToPage = p => { went = p; return true; };

            // A Layers widget opens in the editor and says how far its changes go.
            page.NewWidget.Execute(null);
            Assert.True(page.ShowWidgets);
            Assert.True(page.PickingType);
            page.OwnTypes.Single(t => t.Type.Id == WidgetTypes.Layers).Pick.Execute(null);
            Assert.True(page.IsWidget);
            Assert.Contains("/widget/", page.StageUrl);
            Assert.Contains("Not on a canvas yet", page.WidgetReach);
            page.AddText.Execute(null);
            var alertId = page.Canvas!.Id;
            Assert.Single(host.Widgets.Find(alertId)!.Layers);
            page.AddWidget.Execute(null);
            Assert.Contains("can not hold another widget", page.Message);
            page.Back.Execute(null);
            Assert.True(page.IsList);
            Assert.True(page.ShowWidgets);
            Assert.Equal("Widget", Assert.Single(page.Widgets).Name);

            // A source with a page of its own shows its settings, with a button to that page.
            page.SourceTypes.Single(t => t.Type.Id == "timer").Pick.Execute(null);
            Assert.True(page.HasSettings);
            Assert.Equal("Timers", page.SettingsPage);
            page.OpenSettingsPage.Execute(null);
            Assert.Equal("Timers", went);
            page.CloseSettings.Execute(null);
            page.OwnTypes.Single(t => t.Type.Id == WidgetTypes.Page).Pick.Execute(null);
            page.SettingsUrl = "example.com/songs";
            Assert.Equal("https://example.com/songs", page.Widgets.Single(w => w.Name == "Web page").Widget.Url);
            page.SettingsUrl = "not a web address at all";
            Assert.Contains("Type a web address", page.Message);
            page.CloseSettings.Execute(null);

            // On a canvas: Add > Widget, one layer, made smaller to fit.
            var c = host.Canvases.New("Gaming", 1280, 720);
            page.ShowCanvases = true;
            page.Canvases.Single(x => x.Canvas.Id == c.Id).Open.Execute(null);
            page.AddWidget.Execute(null);
            Assert.True(page.PickingWidget);
            page.WidgetChoices.Single(w => w.Widget.Type == "timer").Place.Execute(null);
            var layer = host.Canvases.Find(c.Id)!.Layers.Single();
            Assert.Equal((CanvasKinds.Widget, 600.0, 200.0), (layer.Kind, layer.W, layer.H));
            page.AddWidget.Execute(null);
            page.WidgetChoices.Single(w => w.Widget.Id == alertId).Place.Execute(null);
            Assert.True(page.IsWidgetLayer);
            Assert.Contains("on 1 canvas", page.PickedWidgetText);

            // Edit widget from the canvas, then Back goes back to the canvas.
            page.EditPickedWidget.Execute(null);
            Assert.True(page.IsWidget);
            Assert.Contains("Changes show on 1 canvas: Gaming", page.WidgetReach);
            page.Back.Execute(null);
            Assert.Equal(c.Id, page.Canvas!.Id);
            Assert.False(page.IsWidget);
            page.Back.Execute(null);

            // Deleting asks first, naming the canvases it is on.
            page.ShowWidgets = true;
            var card = page.Widgets.Single(w => w.Widget.Id == alertId);
            Assert.Equal("On 1 canvas", card.Used);
            card.Delete.Execute(null);   // cancelled
            Assert.NotNull(host.Widgets.Find(alertId));
            Assert.Contains("Gaming", ((ConfirmDialog)ui.Dialogs[^1]).Message);
            ui.Answers.Enqueue(dialog => dialog.Ok.Execute(null));
            card.Delete.Execute(null);
            Assert.Null(host.Widgets.Find(alertId));
            Assert.DoesNotContain(page.Widgets, w => w.Widget.Id == alertId);
        }
    }

    // ------------------------------------------------------------------ 4b: the PNG Tuber lives in its widget

    [Fact]
    public async Task The_PNG_Tuber_editor_opens_in_its_widget_and_has_no_page_of_its_own()
    {
        var (session, shell, ui, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var host = session.Host;
            Assert.Throws<InvalidOperationException>(() => shell.Find("PNG Tuber"));
            var page = shell.Canvases;
            Assert.NotNull(page.Tuber);

            // A new PNG Tuber widget opens the PNG Tuber editor, with the widget's bar above it.
            page.NewWidget.Execute(null);
            page.OwnTypes.Single(t => t.Type.Id == WidgetTypes.PngTuber).Pick.Execute(null);
            Assert.True(page.IsTuber);
            Assert.False(page.IsList);
            Assert.False(page.HasSettings);
            Assert.Equal("PNG Tuber", page.Title);
            Assert.Contains("Not on a canvas yet", page.WidgetReach);
            Assert.Null(page.Tuber!.EditingNote);   // it follows the one on show
            var widget = host.Widgets.All.Single(w => w.Type == WidgetTypes.PngTuber);

            // Pinning it to another avatar edits that one without putting it on show.
            var shown = host.PngTuber;
            var (other, _) = host.PngTubers.Add("Cozy");
            Assert.NotNull(other);
            Assert.Same(shown, host.PngTuber);
            page.SettingsAvatar = "Cozy";
            Assert.Equal("Cozy", host.Widgets.Find(widget.Id)!.Avatar);
            Assert.Same(shown, host.PngTuber);
            Assert.Contains("Editing Cozy", page.Tuber.EditingNote);
            Assert.Contains(page.PageMenu(), m => m.Header == "Back to widgets");

            // Back goes to the widgets, and the search's PNG Tuber opens the same widget again.
            page.Back.Execute(null);
            Assert.True(page.IsList);
            Assert.True(page.ShowWidgets);
            Assert.False(page.IsTuber);
            page.OpenPngTuber();
            Assert.True(page.IsTuber);
            Assert.Single(host.Widgets.All, w => w.Type == WidgetTypes.PngTuber);
            Assert.Contains("Editing Cozy", page.Tuber.EditingNote);
            page.SettingsAvatar = "The one on show";
            Assert.Null(page.Tuber.EditingNote);
            shell.Search.Open();
            shell.Search.Query = "png tuber";
            Assert.Equal("PNG Tuber", shell.Search.Results.First().Title);

            // From a canvas: Edit widget opens it, Back returns to the canvas.
            page.Back.Execute(null);
            var c = host.Canvases.New("Gaming");
            c.Layers.Add(Placed(host.Widgets.Find(widget.Id)!));
            host.Canvases.Save(c);
            page.ShowCanvases = true;
            page.Canvases.Single(x => x.Canvas.Id == c.Id).Open.Execute(null);
            page.Layers.Single().Pick.Execute(null);
            page.EditPickedWidget.Execute(null);
            Assert.True(page.IsTuber);
            Assert.Contains("Changes show on 1 canvas: Gaming", page.WidgetReach);
            page.Back.Execute(null);
            Assert.Equal(c.Id, page.Canvas!.Id);
        }
    }

    // ------------------------------------------------------------------ 4c: Chat overlay, Credits and Captions live in their widgets

    [Fact]
    public async Task Chat_overlay_Credits_and_Captions_open_in_their_widgets_and_have_no_pages()
    {
        var (session, shell, ui, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var host = session.Host;
            var page = shell.Canvases;
            foreach (var title in new[] { "Chat overlay", "Credits", "Captions" })
                Assert.Throws<InvalidOperationException>(() => shell.Find(title));

            // A new Chat overlay widget opens the chat overlay editor under the widget's bar, with no avatar picker.
            page.NewWidget.Execute(null);
            page.SourceTypes.Single(t => t.Type.Id == "chat").Pick.Execute(null);
            Assert.True(page.IsEditorOpen);
            Assert.False(page.IsTuber);
            Assert.False(page.HasSettings);
            Assert.IsType<ChatOverlayPage>(page.Editor);
            Assert.Equal("Chat overlay", page.Title);
            Assert.Equal(WidgetLooks.Of("chat").Glyph, page.EditorGlyph);
            Assert.Contains(page.PageMenu(), m => m.Header == "Back to widgets");
            page.Back.Execute(null);
            Assert.True(page.IsList);
            Assert.Null(page.Editor);

            // Searching for Credits or Captions opens a widget of that type, made the first time.
            foreach (var (words, type, editor) in new[] { ("credits", "credits", typeof(CreditsPage)), ("captions", "captions", typeof(CaptionsPage)) })
            {
                shell.Search.Open();
                shell.Search.Query = words;
                shell.Search.Run(shell.Search.Results.First(r => r.Kind == "Overlays"));
                Assert.Same(page, shell.Current);
                Assert.IsType(editor, page.Editor);
                Assert.Single(host.Widgets.All, w => w.Type == type);
            }

            // Searching again opens the same widget, from another source's editor too.
            shell.Search.Open();
            shell.Search.Query = "chat overlay";
            shell.Search.Run(shell.Search.Results.First(r => r.Title == "Chat overlay"));
            Assert.IsType<ChatOverlayPage>(page.Editor);
            Assert.Single(host.Widgets.All, w => w.Type == "chat");
        }
    }

    [Fact]
    public void Someone_with_an_avatar_gets_one_PNG_Tuber_widget_once()
    {
        using var d = new TempUserData();
        var widgets = new CanvasStore(d.Paths.Widgets, new ActivityLog(null), route: "widget");

        // No avatar yet: nothing is made, and it is not made later either.
        Assert.Null(WidgetTypes.MakePngTuberWidget(widgets, avatarMade: false));
        Assert.Null(WidgetTypes.MakePngTuberWidget(widgets, avatarMade: true));
        Assert.Empty(widgets.All);

        // With an avatar: one widget that follows the one on show. Deleting it keeps it deleted.
        File.Delete(Path.Combine(widgets.Folder, WidgetTypes.PngTuberMade));
        var made = WidgetTypes.MakePngTuberWidget(widgets, avatarMade: true);
        Assert.NotNull(made);
        Assert.Equal((WidgetTypes.PngTuber, null, "PNG Tuber"), (made.Type, made.Avatar, made.Name));
        widgets.Delete(made.Id);
        Assert.Null(WidgetTypes.MakePngTuberWidget(widgets, avatarMade: true));
        Assert.Empty(widgets.All);
    }
}
