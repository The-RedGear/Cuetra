using System.Text.Json;
using Cuetra.Core.Activity;
using Cuetra.Core.Events;
using Cuetra.Core.Hosting;
using Cuetra.Core.Overlays;
using Cuetra.Core.Recipes;
using Cuetra.Core.Recipes.Steps;
using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

/// <summary>Canvas steps: recipes show, hide, move and retext layers and play moves, live, without saving.</summary>
public class CanvasStepTests
{
    static CanvasFile Seed(CanvasStore store)
    {
        var c = store.New("Alerts");
        c.Layers.Add(new CanvasLayer { Id = "box", Name = "Box", Kind = CanvasKinds.Shape, X = 100, Y = 200, W = 300, H = 100 });
        c.Layers.Add(new CanvasLayer { Id = "who", Name = "Latest follower", Kind = CanvasKinds.Text, Text = "Nobody yet", W = 400, H = 80 });
        c.Moves.Add(new CanvasMove { Id = "in", Name = "Slide in", Length = 1, OnOpen = false, Lanes = [new CanvasLane { Layer = "box", Prop = CanvasProps.X, Keys = [new() { T = 0, V = -400 }, new() { T = 1, V = 100 }] }] });
        c.Moves.Add(new CanvasMove { Id = "spin", Name = "Spin", Length = 2, Loop = true });
        Assert.Null(store.Save(c));
        return c;
    }

    static JsonElement Layer(JsonElement canvas, string id) => canvas.GetProperty("layers").EnumerateArray().Single(l => l.GetProperty("id").GetString() == id);

    [Fact]
    public async Task Steps_change_what_the_browser_source_shows_and_never_the_saved_canvas()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        var c = Seed(host.Canvases);
        host.Store.Save(new Recipe { Id = "alert", Name = "Follower alert", Steps =
        {
            Make.Step("canvas.text", ("canvas", "alerts"), ("layer", "latest follower"), ("text", "Thanks %who%!")),
            Make.Step("canvas.show", ("canvas", "Alerts"), ("layer", "Box"), ("do", "hide")),
            Make.Step("log", ("message", "SHOWN=%canvasLayerShown% ON=%canvas%/%canvasLayer%")),
            Make.Step("canvas.show", ("canvas", "Alerts"), ("layer", "Box")),
            Make.Step("canvas.place", ("canvas", "Alerts"), ("layer", "Box"), ("x", "+50"), ("y", "-20"), ("opacity", "40"), ("seconds", "0.5"), ("ease", "bounce")),
            Make.Step("log", ("message", "AT=%canvasLayerX%,%canvasLayerY% OP=%canvasLayerOpacity%")),
            Make.Step("canvas.play", ("canvas", "Alerts"), ("move", "slide IN"), ("loop", "once")),
            Make.Step("log", ("message", "MOVE=%canvasMove%")),
        } });
        host.ReloadRecipes();

        var r = await host.Runtime.RunAsync("alert", new Dictionary<string, object?> { ["who"] = "Bob" });
        Assert.True(r.Success, r.Error);
        var log = string.Join("\n", host.Activity.Snapshot().Select(e => e.Message));
        Assert.Contains("SHOWN=false ON=Alerts/Box", log);
        Assert.Contains("AT=150,-20 OP=40", log);
        Assert.Contains("MOVE=Slide in", log);

        using var json = JsonDocument.Parse(host.Canvases.Json(c.Id)!);
        var root = json.RootElement;
        Assert.Equal("Thanks Bob!", Layer(root, "who").GetProperty("text").GetString());
        var box = Layer(root, "box");
        Assert.False(box.GetProperty("hidden").GetBoolean());            // hidden, then toggled back
        Assert.Equal((150.0, -20.0, 0.4), (box.GetProperty("x").GetDouble(), box.GetProperty("y").GetDouble(), box.GetProperty("op").GetDouble()));
        Assert.Equal("0.5", box.GetProperty("tw")[1].GetRawText());
        Assert.Equal("bounce", box.GetProperty("tw")[2].GetString());
        var play = Assert.Single(root.GetProperty("plays").EnumerateArray());
        Assert.Equal(("in", false), (play.GetProperty("m").GetString(), play.GetProperty("loop").GetBoolean()));
        var moves = root.GetProperty("moves").EnumerateArray().ToList();
        Assert.False(moves[0].GetProperty("auto").GetBoolean());          // waits for a step
        Assert.True(moves[1].GetProperty("auto").GetBoolean());

        // The editor and the saved file still have the canvas as it was made.
        using var editing = JsonDocument.Parse(host.Canvases.Json(c.Id, editing: true)!);
        Assert.Equal("Nobody yet", Layer(editing.RootElement, "who").GetProperty("text").GetString());
        Assert.Equal(100, host.Canvases.Find(c.Id)!.Layers[0].X);
        Assert.Empty(editing.RootElement.GetProperty("plays").EnumerateArray());

        // Stop and Reset.
        host.Store.Save(new Recipe { Id = "stop", Name = "Stop", Steps = { Make.Step("canvas.stop", ("canvas", "Alerts")) } });
        host.ReloadRecipes();
        Assert.True((await host.Runtime.RunAsync("stop")).Success);
        using (var stopped = JsonDocument.Parse(host.Canvases.Json(c.Id)!))
        {
            Assert.Empty(stopped.RootElement.GetProperty("plays").EnumerateArray());
            Assert.All(stopped.RootElement.GetProperty("moves").EnumerateArray(), m => Assert.False(m.GetProperty("auto").GetBoolean()));
        }
        host.Store.Save(new Recipe { Id = "reset", Name = "Reset", Steps = { Make.Step("canvas.reset", ("canvas", "Alerts")) } });
        host.ReloadRecipes();
        Assert.True((await host.Runtime.RunAsync("reset")).Success);
        using var reset = JsonDocument.Parse(host.Canvases.Json(c.Id)!);
        Assert.Equal("Nobody yet", Layer(reset.RootElement, "who").GetProperty("text").GetString());
        Assert.Equal(100, Layer(reset.RootElement, "box").GetProperty("x").GetDouble());
        Assert.Equal(1, reset.RootElement.GetProperty("resets").GetInt64());
        Assert.True(reset.RootElement.GetProperty("moves")[1].GetProperty("auto").GetBoolean());
    }

    [Fact]
    public async Task A_wrong_canvas_layer_move_or_number_names_what_there_is()
    {
        using var d = new TempUserData();
        await using var host = new ShowHost(d.Paths, writeLogFiles: false);
        Seed(host.Canvases);
        async Task<string?> Run(params (string, string)[] args)
        {
            var kind = args[0].Item2;
            host.Store.Save(new Recipe { Id = "x", Name = "X", Steps = { Make.Step(kind, args[1..]) } });
            host.ReloadRecipes();
            return (await host.Runtime.RunAsync("x")).Error;
        }
        Assert.Contains("no canvas called \"Gaming\". Yours are Alerts", await Run(("k", "canvas.show"), ("canvas", "Gaming"), ("layer", "Box")));
        Assert.Contains("no layer called \"Cat\". It has Latest follower, Box", await Run(("k", "canvas.show"), ("canvas", "Alerts"), ("layer", "Cat")));
        Assert.Contains("no move called \"Wave\". It has Slide in, Spin", await Run(("k", "canvas.play"), ("canvas", "Alerts"), ("move", "Wave")));
        Assert.Contains("X is a number", await Run(("k", "canvas.place"), ("canvas", "Alerts"), ("layer", "Box"), ("x", "left")));
        Assert.Contains("Box on Alerts is a shape layer, not text", await Run(("k", "canvas.text"), ("canvas", "Alerts"), ("layer", "Box"), ("text", "hi")));
        Assert.Contains("Ease is one of", await Run(("k", "canvas.place"), ("canvas", "Alerts"), ("layer", "Box"), ("x", "1"), ("ease", "wobble")));
        Assert.Contains("pick a canvas", await Run(("k", "canvas.reset"), ("canvas", "")));
    }

    [Fact]
    public void Canvas_steps_are_in_the_Overlays_menu_and_really_happen_in_practice_runs()
    {
        foreach (var kind in new[] { "canvas.show", "canvas.place", "canvas.text", "canvas.play", "canvas.stop", "canvas.reset" })
        {
            Assert.Equal("Overlays", Catalog.Steps.Single(s => s.Kind == kind).Category);
            Assert.Equal(PracticeRule.ForReal, PracticeSteps.For(Make.Step(kind)));
        }
    }

    [Fact]
    public async Task The_browser_source_hears_a_change_at_once_and_the_editor_change_too()
    {
        using var d = new TempUserData();
        var store = new CanvasStore(d.Paths.Canvases, new ActivityLog(null));
        var c = Seed(store);
        using var overlay = new AlertOverlay(0) { Canvases = store };
        using var http = new HttpClient { BaseAddress = new Uri(overlay.Url) };

        var first = JsonDocument.Parse(await http.GetStringAsync($"canvas/{c.Id}/live?after=-1")).RootElement;
        var ver = first.GetProperty("ver").GetInt64();
        var waiting = http.GetStringAsync($"canvas/{c.Id}/live?after={ver}");
        await Task.Delay(300);
        Assert.False(waiting.IsCompleted);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        store.Live.Change(c.Id, "who", l => l.Text = "Alice");
        var answer = JsonDocument.Parse(await waiting).RootElement;
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(2), "the answer came with the change, not on a timer");
        Assert.Equal("Alice", Layer(answer, "who").GetProperty("text").GetString());
        Assert.NotEqual(first.GetProperty("rev").GetString(), answer.GetProperty("rev").GetString());

        // Saving in the editor wakes it too.
        var again = http.GetStringAsync($"canvas/{c.Id}/live?after={answer.GetProperty("ver").GetInt64()}");
        var saved = store.Find(c.Id)!;
        saved.Layers[0].X = 777;
        store.Save(saved);
        Assert.Equal(777, Layer(JsonDocument.Parse(await again).RootElement, "box").GetProperty("x").GetDouble());
        Assert.Equal(404, (int)(await http.GetAsync("canvas/nope/live?after=-1")).StatusCode);
    }

    [Fact]
    public void A_played_move_says_how_long_ago_it_started_so_a_page_opened_late_catches_up()
    {
        using var d = new TempUserData();
        var store = new CanvasStore(d.Paths.Canvases, new ActivityLog(null));
        var c = Seed(store);
        var now = DateTimeOffset.UtcNow;
        store.Live.Now = () => now;
        store.Live.Play(c.Id, "in", null);
        now = now.AddSeconds(2.5);
        using var json = JsonDocument.Parse(store.Json(c.Id)!);
        var play = json.RootElement.GetProperty("plays")[0];
        Assert.Equal(2.5, play.GetProperty("ago").GetDouble(), 3);
        Assert.Equal(JsonValueKind.Null, play.GetProperty("loop").ValueKind);   // as the move is set
        var rev = json.RootElement.GetProperty("rev").GetString();
        now = now.AddSeconds(1);
        using var later = JsonDocument.Parse(store.Json(c.Id)!);
        Assert.Equal(rev, later.RootElement.GetProperty("rev").GetString());       // time passing is not a change
    }

    // ------------------------------------------------------------------ the Test bar

    [Fact]
    public async Task The_Test_bar_runs_recipes_simulated_and_shows_the_canvas_live()
    {
        var (session, _, ui, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var host = session.Host;
            var c = Seed(host.Canvases);
            var page = new CanvasesPage(session, ui);
            page.Canvases.Single(x => x.Canvas.Id == c.Id).Open.Execute(null);
            Assert.Contains("No recipe uses this canvas", page.UsedBy);
            Assert.Contains("?edit=1", page.StageUrl);

            await page.TestAsync(OverlayTestKind.Follow);
            Assert.True(page.LiveView);
            Assert.DoesNotContain("?edit=1", page.StageUrl);
            Assert.Contains("No recipe reacts to a follow", page.Message);

            var recipe = new Recipe { Id = "f", Name = "Follow alert", Steps = { Make.Step("canvas.text", ("canvas", "Alerts"), ("layer", "Latest follower"), ("text", "%user%")) } };
            recipe.Triggers.Add(new Trigger { Kind = TriggerKind.Event, Source = "twitch", Type = "channel.follow" });
            host.Store.Save(recipe);
            host.ReloadRecipes();
            Assert.Equal("Used by Follow alert", page.UsedBy);
            await page.TestAsync(OverlayTestKind.Follow);
            Assert.Contains("1 recipe ran, simulated", page.Message);
            Assert.Equal("TestViewer", host.Canvases.Live.Layer(c.Id, "who")!.Text);

            // Chat goes in as a practice chat line: chat pages on the canvas draw it, and a chat recipe runs once.
            var said = new Recipe { Id = "c", Name = "Chat echo", Steps = { Make.Step("canvas.text", ("canvas", "Alerts"), ("layer", "Latest follower"), ("text", "%message%")) } };
            said.Triggers.Add(new Trigger { Kind = TriggerKind.Event, Source = "twitch", Type = EventTypes.ChatMessage });
            host.Store.Save(said);
            host.ReloadRecipes();
            await page.TestAsync(OverlayTestKind.Chat);
            Assert.Contains("ran, simulated", page.Message);
            Assert.Single(host.Runtime.History.Recent(), r => r.RecipeName == "Chat echo" && r.Simulated);   // once, not twice
            Assert.Equal("Great stream!", host.Canvases.Live.Layer(c.Id, "who")!.Text);
            var line = Assert.Single(host.ChatOverlay.Lines, l => l.Kind == "chat");
            Assert.Equal(("Great stream!", "testviewer"), (string.Concat(line.Parts.Select(p => p.Text)), line.Login));
            Assert.Contains(host.Chat.Lines, e => e.Simulated && e.Message?.Text == "Great stream!");

            // Live is for looking: the stage and keys do not change the canvas.
            Assert.False(page.StagePress(200, 250));
            Assert.False(page.Key("Delete", false, false, false));
            Assert.True(page.Key("Escape", false, false, false));
            Assert.False(page.LiveView);
            Assert.Equal(2, host.Canvases.Find(c.Id)!.Layers.Count);

            page.ResetLive.Execute(null);
            Assert.Null(host.Canvases.Live.Layer(c.Id, "who"));

            page.MoveIndex = 1;
            Assert.True(page.MoveOnOpen);
            page.MoveOnOpen = false;
            Assert.False(host.Canvases.Find(c.Id)!.Moves[1].OnOpen);
        }
    }
}
