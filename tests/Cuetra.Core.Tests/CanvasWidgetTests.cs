using System.Text.Json;
using Cuetra.Core.Activity;
using Cuetra.Core.Events;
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
        Assert.Contains("src=\"/chat\"", frame);
        Assert.Contains($"/widget/{chat.Id}/live", frame);   // it fades out while the widget is off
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
            page.SourceTypes.Single(t => t.Type.Id == "ads").Pick.Execute(null);
            Assert.True(page.HasSettings);
            Assert.Equal("Ads", page.SettingsPage);
            page.OpenSettingsPage.Execute(null);
            Assert.Equal("Ads", went);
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
            page.WidgetChoices.Single(w => w.Widget.Type == "ads").Place.Execute(null);
            var layer = host.Canvases.Find(c.Id)!.Layers.Single();
            Assert.Equal((CanvasKinds.Widget, 700.0, 160.0), (layer.Kind, layer.W, layer.H));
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

    // ------------------------------------------------------------------ 4d: data widgets

    [Fact]
    public void A_goal_widget_shows_the_goal_in_its_words_and_says_when_it_is_done()
    {
        using var d = new TempUserData();
        var log = new ActivityLog(null);
        var widgets = new CanvasStore(d.Paths.Widgets, log, route: "widget");
        using var goals = new Cuetra.Core.Goals.GoalService(d.Paths.Goals, new Cuetra.Core.Events.EventBus(log), log, runLoop: false);
        var id = goals.Save(new Cuetra.Core.Goals.GoalDefinition { Name = "Monthly subs", Type = Cuetra.Core.Goals.GoalType.Counter, Target = 100 }, startAt: 62);
        var data = new DataWidgets { Goals = goals, Lookup = n => n == "game" ? (true, "Celeste") : (false, null) };
        var w = Widget(widgets, "Sub goal", WidgetTypes.Goal, x => x.Data = new WidgetData { Source = id, Text = "%current% / %target% subs in %game%", DoneText = "Done!" });

        var s = data.Read(w);
        Assert.Equal((WidgetData.Bar, 62m, 100m, 62), (s.Look, s.Value, s.Max, s.Percent));
        Assert.Equal("62 / 100 subs in Celeste", s.Text);
        Assert.Equal("Monthly subs", s.Label);
        Assert.False(s.Done);
        Assert.Null(s.Note);

        // Try moves the preview only: the real goal is left alone, and the browser source in OBS too.
        data.TryAdd(w.Id, 38);
        Assert.Equal("Done!", data.Read(w, preview: true).Text);
        Assert.True(data.Read(w, preview: true).Done);
        Assert.Equal(62m, data.Read(w).Value);
        Assert.Equal(62m, goals.Get(id)!.Value);
        data.TryReset(w.Id);
        Assert.Equal(62m, data.Read(w, preview: true).Value);
        data.TryFill(w);
        Assert.Equal(100, data.Read(w, preview: true).Percent);

        // A goal that was deleted says so in the preview, and only there.
        goals.Delete(id);
        Assert.Contains("goal is gone", data.Read(w).Note);
        Assert.Contains("goal is gone", data.Json(w, preview: true));
        Assert.DoesNotContain("goal is gone", data.Json(w, preview: false));
    }

    [Fact]
    public void Counter_variable_viewers_and_top_list_widgets_read_what_Cuetra_already_has()
    {
        using var d = new TempUserData();
        var widgets = new CanvasStore(d.Paths.Widgets, new ActivityLog(null), route: "widget");
        var vars = new Dictionary<string, object?> { ["deaths"] = "17", ["most"] = "20", ["song"] = "Midnight City" };
        var data = new DataWidgets
        {
            Lookup = n => vars.TryGetValue(n, out var v) ? (true, v) : (false, null),
            Live = () => new Dictionary<string, object?> { ["viewers"] = 1284, ["viewers.twitch"] = 900 },
            Board = q => new { statTitle = "Messages", entries = new[] { new { rank = 1, user = "Ava", display = "12,400" }, new { rank = 2, user = "Bo", display = "9,870" } } },
        };

        // A counter is a number variable; a most can be a %variable% too.
        var counter = Widget(widgets, "Deaths", WidgetTypes.Counter, x => x.Data = new WidgetData { Source = "%deaths%", Max = "%most%", Look = WidgetData.Ring });
        var s = data.Read(counter);
        Assert.Equal((WidgetData.Ring, 17m, 20m, 85, "17"), (s.Look, s.Value, s.Max, s.Percent, s.Text));
        vars["deaths"] = "20";
        Assert.True(data.Read(counter).Done);

        // A variable shows its text; one nobody set yet says so.
        var song = Widget(widgets, "Song", WidgetTypes.Variable, x => x.Data = new WidgetData { Source = "song", Text = "Now playing: %current%" });
        Assert.Equal("Now playing: Midnight City", data.Read(song).Text);
        Assert.Equal(WidgetData.Number, data.Read(song).Look);
        var missing = Widget(widgets, "Follower", WidgetTypes.Variable, x => x.Data = new WidgetData { Source = "lastFollower" });
        Assert.Contains("%lastFollower% has no value yet", data.Read(missing).Note);

        // Viewers: all platforms, or one.
        var viewers = Widget(widgets, "Viewers", WidgetTypes.Viewers);
        Assert.Equal("1,284", data.Read(viewers).Text);
        viewers.Data = new WidgetData { Source = "viewers.twitch", Text = "%current% on %name%" };
        Assert.Equal("900 on Viewers on Twitch", data.Read(viewers).Text);

        // A top list makes one line a place, and only offers its own looks.
        var top = Widget(widgets, "Top chat", WidgetTypes.TopList, x => x.Data = new WidgetData { Look = WidgetData.Ring });
        var t = data.Read(top);
        Assert.Equal(WidgetData.List, t.Look);
        Assert.Equal(["1. Ava  12,400", "2. Bo  9,870"], t.Items.Select(i => i.Text));

        // Colors that are not colors are left to the theme.
        counter.Data!.Fill = "red; background:url(x)";
        counter.Data.TextColor = "#59D18C";
        Assert.Equal(("", "#59D18C"), (data.Read(counter).Fill, data.Read(counter).TextColor));
    }

    [Fact]
    public async Task A_data_widget_is_its_own_browser_source()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        host.Variables.SetGlobal("deaths", "3");
        var w = Widget(host.Widgets, "Deaths", WidgetTypes.Counter, x => x.Data = new WidgetData { Source = "deaths" });
        using var http = new HttpClient { BaseAddress = new Uri(host.Overlay.Url) };

        Assert.Contains("Cuetra data widget", await http.GetStringAsync($"widget/{w.Id}"));
        var json = JsonDocument.Parse(await http.GetStringAsync($"widget/{w.Id}/data.json")).RootElement;
        Assert.Equal(("3", WidgetData.Number), (json.GetProperty("text").GetString(), json.GetProperty("look").GetString()));
        host.Variables.AddGlobal("deaths", 1);
        Assert.Equal("4", JsonDocument.Parse(await http.GetStringAsync($"widget/{w.Id}/data.json")).RootElement.GetProperty("text").GetString());
        Assert.Equal("/widget/" + w.Id, WidgetTypes.Src(w));
    }

    [Fact]
    public async Task Data_widgets_are_made_and_edited_on_the_Widgets_tab()
    {
        var (session, _, ui, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var host = session.Host;
            var page = new CanvasesPage(session, ui);

            // Show data has its own group; a Counter makes a number variable and opens its editor.
            page.NewWidget.Execute(null);
            Assert.Equal(["Goal", "Timer", "Viewers", "Counter", "Variable", "Top list"], page.DataTypes.Select(t => t.Title));
            Assert.DoesNotContain(page.SourceTypes, t => t.Type.Data);
            page.DataTypes.Single(t => t.Type.Id == WidgetTypes.Counter).Pick.Execute(null);
            Assert.True(page.IsDataOpen);
            Assert.False(page.IsList);
            Assert.False(page.HasSettings);
            Assert.True(page.DataIsCounter);
            Assert.Equal("counter", page.DataSource);
            Assert.Equal("0", host.Variables.GetGlobal("counter")!.Value);
            Assert.Contains("?preview=1", page.DataPreviewUrl);

            // Its buttons change the real counter.
            page.DataPlus.Execute(null);
            page.DataPlus.Execute(null);
            Assert.Equal(2m, decimal.Parse(host.Variables.GetGlobal("counter")!.Value));
            page.DataSource = "deaths";
            Assert.Equal("0", host.Variables.GetGlobal("deaths")!.Value);
            page.DataSource = "no spaces please";
            Assert.Contains("letters, numbers", page.Message);
            Assert.Equal("deaths", page.DataSource);

            // Look and motion are saved on the widget.
            page.DataLookIndex = page.DataLookTitles.ToList().IndexOf("Pill");
            page.DataChangeIndex = 1;
            page.DataOwnColors = true;
            page.DataFill.Hex = "#59D18C";
            var saved = host.Widgets.All.Single(w => w.Type == WidgetTypes.Counter).Data!;
            Assert.Equal((WidgetData.Pill, WidgetData.Pop, "#59D18C"), (saved.Look, saved.Change, saved.Fill));
            page.DataOwnColors = false;
            Assert.Null(host.Widgets.All.Single(w => w.Type == WidgetTypes.Counter).Data!.Fill);

            // Back to the list, where the card says what it shows and goes to OBS without a canvas.
            page.Back.Execute(null);
            Assert.False(page.IsDataOpen);
            Assert.True(page.IsList);
            var card = page.Widgets.Single(w => w.Widget.Type == WidgetTypes.Counter);
            Assert.Equal("Counter · %deaths%", card.Detail);
            Assert.NotNull(card.AddToObs);

            // A goal widget's Try buttons move the preview only.
            var goal = host.Goals.Save(new Cuetra.Core.Goals.GoalDefinition { Name = "Subs", Type = Cuetra.Core.Goals.GoalType.Counter, Target = 10 }, startAt: 4);
            page.NewWidget.Execute(null);
            page.DataTypes.Single(t => t.Type.Id == WidgetTypes.Goal).Pick.Execute(null);
            Assert.Contains(page.DataSources, x => x.Id == goal);
            page.DataSource = goal;
            page.DataPlus.Execute(null);
            Assert.Equal(4m, host.Goals.Get(goal)!.Value);
            var w = host.Widgets.All.Single(x => x.Type == WidgetTypes.Goal);
            Assert.Equal(5m, host.DataWidgets.Read(w, preview: true).Value);
            page.Back.Execute(null);
            Assert.Equal(4m, host.DataWidgets.Read(w, preview: true).Value);
        }
    }

    // ------------------------------------------------------------------ Every builder shares the Canvas editor's header

    [Fact]
    public async Task Every_widget_builder_has_Add_to_OBS_and_Copy_browser_source_in_its_header()
    {
        var (session, shell, ui, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var page = shell.Canvases;
            Assert.Null(page.EditorNote);
            Assert.Null(page.EditorSource);

            // The builders shown under a widget's header: each gives the header its two OBS buttons.
            foreach (var type in new[] { WidgetTypes.PngTuber, "chat", "credits", "captions" })
            {
                page.NewWidget.Execute(null);
                page.SourceTypes.Concat(page.OwnTypes).Single(t => t.Type.Id == type).Pick.Execute(null);
                Assert.True(page.IsEditorOpen, type);
                Assert.NotNull(page.EditorSource);
                Assert.Same(page.Editor, page.EditorSource);
                Assert.NotNull(page.EditorSource!.AddToObs);
                Assert.NotNull(page.EditorSource.CopyBrowserSource);
                Assert.False(string.IsNullOrEmpty(page.EditorNote), type);
                page.Back.Execute(null);
                Assert.Null(page.EditorNote);
                Assert.Null(page.EditorSource);
            }

            // Every builder that can open there is one.
            Assert.All(page.Editors.Values, e => Assert.IsAssignableFrom<IBuilderSource>(e));
        }
    }

    // ------------------------------------------------------------------ your page widgets, size, on and off

    [Fact]
    public async Task A_your_page_widget_serves_its_folder_and_fades_when_turned_off()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var gear = Path.Combine(d.Paths.Root, "Gearworks");
        Directory.CreateDirectory(Path.Combine(gear, "Wheel Spin Widget"));
        Directory.CreateDirectory(Path.Combine(gear, "shared"));
        File.WriteAllText(Path.Combine(gear, "Wheel Spin Widget", "wheel.html"), "<link href=\"../shared/base.css\">wheel");
        File.WriteAllText(Path.Combine(gear, "shared", "base.css"), "body{}");
        File.WriteAllText(Path.Combine(d.Paths.Root, "secret.txt"), "not yours");
        var wheel = Widget(host.Widgets, "Wheel", WidgetTypes.Files, w => (w.Folder, w.Start) = (gear, "Wheel Spin Widget/wheel.html"));
        var c = host.Canvases.New("Gameplay");
        var l = Placed(wheel); l.Id = "wh";
        c.Layers.Add(l);
        host.Canvases.Save(c);
        using var http = new HttpClient { BaseAddress = new Uri(host.Overlay.Url) };

        // The page and the files it shares one folder up load, and nothing outside its folder does.
        var src = $"/widget/{wheel.Id}/files/Wheel%20Spin%20Widget/wheel.html";
        Assert.Equal(src, WidgetTypes.Src(wheel));
        Assert.Equal(src, Layer(host.Canvases.Json(c.Id)!, "wh").GetProperty("src").GetString());
        Assert.Contains("wheel", await http.GetStringAsync(src));
        Assert.Equal("body{}", await http.GetStringAsync($"widget/{wheel.Id}/files/shared/base.css"));
        Assert.False((await http.GetAsync($"widget/{wheel.Id}/files/..%2Fsecret.txt")).IsSuccessStatusCode);
        Assert.Null(host.Widgets.WidgetFile(wheel.Id, "../secret.txt"));
        Assert.Contains($"/widget/{wheel.Id}/live", await http.GetStringAsync($"widget/{wheel.Id}"));

        // Turned off: saved, on its own link and on the canvas, and it stays after a restart of the store.
        var waiting = http.GetStringAsync($"widget/{wheel.Id}/live?after={JsonDocument.Parse(await http.GetStringAsync($"widget/{wheel.Id}/live?after=-1")).RootElement.GetProperty("ver").GetInt64()}");
        Assert.False(host.Widgets.SetOn(wheel.Id, false));
        Assert.False(JsonDocument.Parse(await waiting).RootElement.GetProperty("on").GetBoolean());
        Assert.True(Layer(host.Canvases.Json(c.Id)!, "wh").GetProperty("off").GetBoolean());
        Assert.True(new CanvasStore(d.Paths.Widgets, new ActivityLog(null), route: "widget").Find(wheel.Id)!.Off);
        Assert.Contains("Turned the widget Wheel off", string.Join("\n", host.Activity.Snapshot().Select(e => e.Message)));
        Assert.True(host.Widgets.SetOn(wheel.Id, null));   // toggle
        Assert.False(Layer(host.Canvases.Json(c.Id)!, "wh").GetProperty("off").GetBoolean());
        Assert.Null(host.Widgets.SetOn("gone", true));

        // A copy keeps the page and the switch, so a second size is one click.
        host.Widgets.SetOn(wheel.Id, false);
        var copy = host.Widgets.Duplicate(wheel.Id);
        Assert.Equal((WidgetTypes.Files, gear, "Wheel Spin Widget/wheel.html", true), (copy.Type, copy.Folder, copy.Start, copy.Off));
    }

    [Fact]
    public async Task The_turn_widget_step_switches_a_widget_on_off_and_toggles_it()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var chat = Widget(host.Widgets, "Chat under cam", "chat");
        host.Store.Save(new Recipe { Id = "off", Name = "Chat off", Steps = { Make.Step("widget.turn", ("widget", "chat UNDER cam"), ("do", "off")) } });
        host.Store.Save(new Recipe { Id = "flip", Name = "Chat flip", Steps = { Make.Step("widget.turn", ("widget", "Chat under cam")) } });
        host.Store.Save(new Recipe { Id = "bad", Name = "Bad", Steps = { Make.Step("widget.turn", ("widget", "Nope")) } });
        host.Store.Save(new Recipe { Id = "odd", Name = "Odd", Steps = { Make.Step("widget.turn", ("widget", "Chat under cam"), ("do", "maybe")) } });
        host.ReloadRecipes();

        Assert.True((await host.Runtime.RunAsync("off")).Success);
        Assert.True(host.Widgets.Find(chat.Id)!.Off);
        Assert.True((await host.Runtime.RunAsync("flip")).Success);
        Assert.False(host.Widgets.Find(chat.Id)!.Off);
        Assert.Contains("Yours are Chat under cam", (await host.Runtime.RunAsync("bad")).Error);
        Assert.Contains("on, off or toggle", (await host.Runtime.RunAsync("odd")).Error);
        Assert.Contains("from the recipe Chat off", string.Join("\n", host.Activity.Snapshot().Select(e => e.Message)));
    }

    [Fact]
    public async Task Your_pages_become_widgets_with_their_own_size_switch_and_copies()
    {
        var (session, _, ui, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var host = session.Host;
            var page = new CanvasesPage(session, ui);
            var folder = Path.Combine(d.Paths.Root, "Chat");
            Directory.CreateDirectory(folder);
            var file = Path.Combine(folder, "chat.html");
            File.WriteAllText(file, "chat");
            var row = new OverlayRow(new OverlayEntry { Name = "Chat", Path = file, Width = 600, Height = 250 }, file, false, true);

            var made = page.MakeWidgetFrom(row)!;
            Assert.True(page.ShowWidgets);
            Assert.Equal((WidgetTypes.Files, folder, "chat.html", 600, 250), (made.Type, made.Folder, made.Start, made.Width, made.Height));
            Assert.Equal(made.Id, page.MakeWidgetFrom(row)!.Id);
            Assert.Contains("is a widget already", page.Message);

            // A second size: copy it, then change the copy's size on its card.
            page.Widgets.Single().Duplicate.Execute(null);
            var card = page.Widgets.Single(w => w.Widget.Id != made.Id);
            card.SizeHeight = "800";
            Assert.Equal((600, 800), (host.Widgets.Find(card.Widget.Id)!.Width, host.Widgets.Find(card.Widget.Id)!.Height));
            Assert.Equal(250, host.Widgets.Find(made.Id)!.Height);
            page.Widgets.Single(w => w.Widget.Id == made.Id).SizeWidth = "tiny";
            Assert.Contains("two whole numbers", page.Message);
            Assert.Equal(600, host.Widgets.Find(made.Id)!.Width);

            // The switch on the card.
            page.Widgets.Single(w => w.Widget.Id == made.Id).IsOn = false;
            Assert.True(host.Widgets.Find(made.Id)!.Off);
            Assert.Equal("Off", page.Widgets.Single(w => w.Widget.Id == made.Id).OnText);

            // The fade box takes seconds, with or without the s, and says what is wrong with anything else.
            page.Widgets.Single(w => w.Widget.Id == made.Id).Fade = "1.2s";
            Assert.Equal(1.2, host.Widgets.Find(made.Id)!.Fade);
            Assert.Equal("1.2", page.Widgets.Single(w => w.Widget.Id == made.Id).Fade);
            page.Widgets.Single(w => w.Widget.Id == made.Id).Fade = "forever";
            Assert.Contains("number of seconds from 0 to 10", page.Message);
            page.Widgets.Single(w => w.Widget.Id == made.Id).Fade = "0";
            Assert.Contains("at once", page.Message);

            // A Your page widget made from New widget picks its page; one that reaches one folder up serves that folder.
            page.OwnTypes.Single(t => t.Type.Id == WidgetTypes.Files).Pick.Execute(null);
            Assert.True(page.SettingsIsFiles);
            Assert.Equal("No page picked yet", page.SettingsPagePath);
            File.WriteAllText(file, "<script src=\"../shared/x.js\"></script>");
            ui.NextOpenPath = file;
            page.PickWidgetPage.Execute(null);
            Assert.Equal(file, page.SettingsPagePath);
            var picked = host.Widgets.All.Single(w => w.Name == "Your page");
            Assert.Equal((d.Paths.Root, "Chat/chat.html"), (picked.Folder, picked.Start));
        }
    }

    [Fact]
    public async Task Widget_turned_on_or_off_fires_for_the_widget_it_picks_and_a_loop_stops()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var wheel = Widget(host.Widgets, "Wheel", WidgetTypes.Files);
        Widget(host.Widgets, "Chat", "chat");
        var follow = new Recipe { Id = "follow", Name = "Follow the wheel" };
        follow.Triggers.Add(new Trigger { Kind = TriggerKind.Event, Source = WidgetTypes.Source, Type = WidgetTypes.TurnedType, EventName = "wheel" });
        follow.Steps.Add(Make.Step("global.set", ("name", "saw"), ("value", "%widget% %widgetOn% %widgetTurnedBy%")));
        // Turns the Chat widget whenever it is turned: a loop, which must stop by itself.
        var loop = new Recipe { Id = "loop", Name = "Loop" };
        loop.Triggers.Add(new Trigger { Kind = TriggerKind.Event, Source = WidgetTypes.Source, Type = WidgetTypes.TurnedType, EventName = "Chat" });
        loop.Steps.Add(Make.Step("widget.turn", ("widget", "Chat")));
        host.Runtime.Load([follow, loop]);
        var fired = new List<ShowEvent>();
        host.Bus.Subscribe("t", (ev, _) => { if (ev.Type == WidgetTypes.TurnedType) lock (fired) fired.Add(ev); return Task.CompletedTask; });

        host.Widgets.SetOn(wheel.Id, false);
        for (var i = 0; i < 100 && host.Variables.GetGlobal("saw") is null; i++) await Task.Delay(20);
        Assert.Equal("Wheel false switch", host.Variables.GetGlobal("saw")!.Value);
        host.Widgets.SetOn(wheel.Id, false);   // already off: nothing fires
        await Task.Delay(100);
        Assert.Single(fired);

        host.Widgets.SetOn(host.Widgets.FindByName("Chat")!.Id, false);
        for (var i = 0; i < 200 && !host.Activity.Snapshot().Any(e => e.Message.Contains("set each other off")); i++) await Task.Delay(20);
        Assert.Contains("widget turns already set each other off", string.Join("\n", host.Activity.Snapshot().Select(e => e.Message)));
        lock (fired) Assert.InRange(fired.Count(e => (string?)e.Data[WidgetTypes.NameKey] == "Chat"), WidgetTypes.MaxChain, WidgetTypes.MaxChain + 1);

        // Simulating the trigger uses the widget it picks.
        var sim = Simulation.EventFor(follow.Triggers[0]);
        Assert.Equal("wheel", sim.Data[WidgetTypes.NameKey]);
        Assert.Contains(Catalog.Triggers, t => t.Type == WidgetTypes.TurnedType);
        Assert.Equal(NameList.Widget, NameLists.Of("widget.turn", "widget"));
    }

    [Fact]
    public void A_widget_fades_for_its_own_time_everywhere_and_the_card_checks_the_box()
    {
        using var d = new TempUserData();
        var log = new ActivityLog(null);
        var widgets = new CanvasStore(d.Paths.Widgets, log, route: "widget");
        var canvases = new CanvasStore(d.Paths.Canvases, log) { Widgets = widgets };
        var chat = Widget(widgets, "Chat", "chat", w => w.Fade = 1.5);
        var c = canvases.New("Gaming");
        var l = Placed(chat); l.Id = "ch";
        c.Layers.Add(l);
        canvases.Save(c);
        Assert.Equal(1.5, JsonDocument.Parse(widgets.Json(chat.Id)!).RootElement.GetProperty("fade").GetDouble());
        Assert.Equal(1.5, Layer(canvases.Json(c.Id)!, "ch").GetProperty("fade").GetDouble());
        Assert.Equal(1.5, widgets.Duplicate(chat.Id).Fade);
        // A fade out of range is brought back in, and a widget from before fades has the usual one.
        var slow = Widget(widgets, "Slow", "chat", w => w.Fade = 99);
        Assert.Equal(CanvasFile.MostFade, slow.Fade);
        Assert.Equal(CanvasFile.DefaultFade, new CanvasFile().Fade);
    }
}
