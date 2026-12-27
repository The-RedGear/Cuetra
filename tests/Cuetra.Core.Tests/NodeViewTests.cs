using System.Text.Json;
using Cuetra.Core.Recipes;
using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

/// <summary>The node view of the Recipes page: the same recipe as the list, drawn as boxes and wires.</summary>
public class NodeViewTests
{
    static Step Log(string text) => Make.Step("log", ("message", text));

    static Recipe Sample(string id) => new()
    {
        Id = id, Name = "Sample " + id,
        Triggers = { new Trigger { Kind = TriggerKind.Command, Command = "!" + id } },
        Steps =
        {
            Log("one"),
            new Step { Kind = "if", Args = { ["left"] = "%user%", ["op"] = "equals", ["right"] = "Sam" }, Then = new() { Log("yes") }, Else = new() },
            Log("two"),
            new Step { Kind = "group", Steps = new() { Log("in") } },
        },
    };

    /// <summary>The steps as saved, without the display-only spots, so two recipes can be compared.</summary>
    static string StepsJson(RecipesViewModel page, string id)
    {
        var json = JsonSerializer.Serialize(page.Items.Single(r => r.Id == id).Recipe.Steps, Core.Storage.Json.Compact);
        return json.Replace("\"" + id + "\"", "\"x\"");
    }

    static StepItem Row(RecipesViewModel page, string message) => page.Steps.Single(s => s.Step?.Arg("message") == message);
    static NodeBox Box(RecipesViewModel page, string message) => page.Nodes!.Boxes.Single(b => b.Step?.Arg("message") == message);
    static NodeBox BoxOf(RecipesViewModel page, string kind) => page.Nodes!.Boxes.Single(b => b.Step?.Kind == kind);

    static async Task<(AppSession, PresentationTests.FakeShell, TempUserData, RecipesViewModel)> OpenWith(params Recipe[] recipes)
    {
        var (session, _, ui, d) = await PresentationTests.Open();
        foreach (var r in recipes) session.Host.Store.Save(r);
        session.Host.ReloadRecipes();
        return (session, ui, d, new RecipesViewModel(session, ui));
    }

    [Fact]
    public async Task Editing_in_the_node_view_makes_the_same_recipe_as_the_list()
    {
        var (session, ui, d, page) = await OpenWith(Sample("a"), Sample("b"));
        using (d) await using (session)
        {
            // List view on a: drag "two" under "yes" in the True result, drag "one" into the group, add a note after "in".
            page.Selected = page.Items.Single(r => r.Id == "a");
            page.Drop(Row(page, "two"), Row(page, "yes"), DropPlace.After);
            page.Drop(Row(page, "one"), page.Steps.Single(s => s.Step?.Kind == "group"), DropPlace.Into);
            ui.Answers.Enqueue(dlg => { ((StepEditorDialog)dlg).Fields.Single(f => f.Spec.Name == "message").Value = "added"; dlg.Ok.Execute(null); });
            Row(page, "in").BuildMenu().Single(m => m.Header == "Add after").Children!.SelectMany(Flatten).Single(m => m.Header == "Write to Activity").Command!.Execute(null);

            // Node view on b: wire "yes" into "two", drop "one" on the group, pick "in" and add from the search.
            page.Selected = page.Items.Single(r => r.Id == "b");
            page.ShowNodes = true;
            Assert.True(page.ShowNodes);
            page.ConnectNodes(Box(page, "yes").Next!, Box(page, "two"));
            page.DropNodeInto(Box(page, "one"), BoxOf(page, "group"));
            page.SelectNode(Box(page, "in"));
            ui.Answers.Enqueue(dlg => { ((StepEditorDialog)dlg).Fields.Single(f => f.Spec.Name == "message").Value = "added"; dlg.Ok.Execute(null); });
            page.PickStep.Execute(Catalog.Step("log"));

            Assert.Equal(StepsJson(page, "a"), StepsJson(page, "b"));
            var steps = session.Host.Runtime.Find("b")!.Steps;
            Assert.Equal(new[] { "if", "group" }, steps.Select(s => s.Kind));
            Assert.Equal(new[] { "yes", "two" }, steps[0].Then!.Select(s => s.Arg("message")));
            Assert.Equal(new[] { "in", "added", "one" }, steps[1].Steps!.Select(s => s.Arg("message")));

            // The list shows what the node view changed.
            Assert.Equal(new[] { "yes", "two" }, page.Steps.Where(s => s.Depth == 2 && s.Step is not null).Select(s => s.Step!.Arg("message")).Take(2));
        }
    }

    static IEnumerable<MenuEntry> Flatten(MenuEntry m) => m.Children is { Count: > 0 } c ? c.SelectMany(Flatten) : new[] { m };

    [Fact]
    public async Task Node_view_draws_triggers_steps_branches_and_groups()
    {
        var (session, _, d, page) = await OpenWith(Sample("a"));
        using (d) await using (session)
        {
            page.Selected = page.Items.Single(r => r.Id == "a");
            var g = page.Nodes!;
            var trigger = Assert.Single(g.Boxes, b => b.IsTrigger);
            var ifBox = BoxOf(page, "if");
            Assert.Equal(new[] { PortKind.True, PortKind.False, PortKind.Next }, ifBox.Outputs.Select(p => p.Kind));
            Assert.Equal(new[] { "True", "False", "After" }, ifBox.Outputs.Select(p => p.Label));

            // The trigger starts "one", "one" runs the If, True leads to "yes", After leads to "two".
            Assert.Contains(g.Wires, w => w.X1 == trigger.Next!.X && w.X2 == Box(page, "one").InX);
            Assert.Contains(g.Wires, w => w.X1 == ifBox.Outputs[0].X && w.Y1 == ifBox.Outputs[0].Y && w.X2 == Box(page, "yes").InX);
            Assert.Contains(g.Wires, w => w.Y1 == ifBox.Outputs[2].Y && w.X2 == Box(page, "two").InX);

            // Steps run left to right; the group holds its step and is drawn under it.
            Assert.True(Box(page, "one").X < ifBox.X && ifBox.X < Box(page, "two").X);
            var group = BoxOf(page, "group");
            Assert.True(group.Contains(Box(page, "in").X + 5, Box(page, "in").Y + 5));
            Assert.Same(group, Box(page, "in").Container);
            Assert.True(g.Boxes.ToList().IndexOf(group) < g.Boxes.ToList().IndexOf(Box(page, "in")));
            Assert.Same(Box(page, "in"), g.HitTest(Box(page, "in").X + 5, Box(page, "in").Y + 5));

            // A step cannot be wired into itself.
            Assert.False(page.CanConnect(ifBox.Outputs[0], ifBox));
            page.ConnectNodes(ifBox.Outputs[0], ifBox);
            Assert.Contains("cannot run inside itself", page.LastResult);
            Assert.Equal(4, session.Host.Runtime.Find("a")!.Steps.Count);
        }
    }

    [Fact]
    public async Task Moved_boxes_keep_their_spot_after_a_reload_and_run_the_same()
    {
        var (session, ui, d, page) = await OpenWith(Sample("a"), Sample("b"));
        using (d) await using (session)
        {
            page.Selected = page.Items.Single(r => r.Id == "a");
            var two = Box(page, "two");
            var nextX = BoxOf(page, "group").X - two.X;

            // While dragging, the wires follow but nothing is saved.
            var preview = page.NodesWhileMoving(two, 900, 400)!;
            Assert.Equal(900, preview.Boxes.Single(b => b.Key == two.Key).X);
            Assert.Null(session.Host.Runtime.Find("a")!.Steps[2].Node);

            page.MoveNode(two, 900, 400);
            page.MoveNode(Assert.Single(page.Nodes!.Boxes, b => b.IsTrigger), 10, 300);
            page.MoveNode(BoxOf(page, "group"), 1300, 600);

            // A fresh page (as after a restart) reads the spots back from the recipe file.
            var again = new RecipesViewModel(session, ui);
            again.Selected = again.Items.Single(r => r.Id == "a");
            Assert.Equal((900d, 400d), (Box(again, "two").X, Box(again, "two").Y));
            Assert.Equal((10d, 300d), (again.Nodes!.Boxes.Single(b => b.IsTrigger).X, again.Nodes.Boxes.Single(b => b.IsTrigger).Y));
            var group = BoxOf(again, "group");
            Assert.Equal((1300d, 600d), (group.X, group.Y));
            Assert.True(group.Contains(Box(again, "in").X + 5, Box(again, "in").Y + 5));   // its step went along
            Assert.True(Box(again, "in").Placed is false);

            // Saved as display only: same steps as the untouched recipe, and they run the same.
            Assert.Equal(StepsJson(again, "b"), JsonSerializer.Serialize(Strip(again.Items.Single(r => r.Id == "a").Recipe.Steps), Core.Storage.Json.Compact).Replace("\"a\"", "\"x\""));
            var file = File.ReadAllText(again.Items.Single(r => r.Id == "a").Recipe.SourceFile!);
            Assert.Contains("\"node\"", file, StringComparison.OrdinalIgnoreCase);
            var scenario = new SimScenario { Trigger = "command", User = "Sam", Message = "!a" };
            var ranA = await session.Host.Runtime.SimulateAsync("a", scenario);
            var ranB = await session.Host.Runtime.SimulateAsync("b", new SimScenario { Trigger = "command", User = "Sam", Message = "!b" });
            Assert.True(ranA.Success, ranA.Error);
            Assert.Equal(ranB.StepsRun, ranA.StepsRun);

            // Tidy up puts every box back in line.
            again.TidyNodes();
            Assert.DoesNotContain(again.Nodes!.Boxes, b => b.Placed);
            Assert.Equal(nextX, BoxOf(again, "group").X - Box(again, "two").X);
        }
    }

    static List<Step> Strip(List<Step> steps)
    {
        var copy = JsonSerializer.Deserialize<List<Step>>(JsonSerializer.Serialize(steps, Core.Storage.Json.Compact), Core.Storage.Json.Compact)!;
        void Clear(List<Step>? list) { foreach (var s in list ?? new()) { s.Node = null; Clear(s.Then); Clear(s.Else); Clear(s.Steps); } }
        Clear(copy);
        return copy;
    }

    [Fact]
    public async Task The_view_is_picked_per_recipe_and_settings_sets_the_default()
    {
        var (session, ui, d, page) = await OpenWith(Sample("a"), Sample("b"));
        using (d) await using (session)
        {
            var prefersNodes = false;
            page.NodesByDefault = () => prefersNodes;
            page.Selected = page.Items.Single(r => r.Id == "a");
            Assert.True(page.ShowList);
            page.ShowNodes = true;
            page.Selected = page.Items.Single(r => r.Id == "b");
            Assert.False(page.ShowNodes);
            prefersNodes = true;
            page.Selected = page.Items.Single(r => r.Id == "a");
            page.Selected = page.Items.Single(r => r.Id == "b");
            Assert.True(page.ShowNodes);   // b was never switched, so it follows Settings
            page.ShowList = true;

            // Remembered after a restart.
            var again = new RecipesViewModel(session, ui) { NodesByDefault = () => false };
            again.Selected = again.Items.Single(r => r.Id == "a");
            Assert.True(again.ShowNodes);
            again.Selected = again.Items.Single(r => r.Id == "b");
            Assert.False(again.ShowNodes);
        }
    }
}
