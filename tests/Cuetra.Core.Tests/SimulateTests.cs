using Cuetra.Core.Events;
using Cuetra.Core.Recipes;
using Cuetra.Presentation;
using static Cuetra.Core.Tests.PresentationTests;

namespace Cuetra.Core.Tests;

public class SimulateTests
{
    static RecipesViewModel Pick(ShellViewModel shell, string id)
    {
        var page = shell.Recipes;
        page.Selected = page.Items.Single(r => r.Id == id);
        return page;
    }

    static void AddScenario(FakeShell ui, string name, string user, string? message = null, bool mod = false, string trigger = "chat.message", params (string, string)[] args) =>
        ui.Answers.Enqueue(d =>
        {
            var e = (ScenarioDialog)d;
            e.Name = name;
            e.User = user;
            e.Message = message ?? "";
            e.IsMod = mod;
            e.TriggerChoice = Catalog.Triggers.Single(t => t.Id == trigger);
            foreach (var (k, v) in args) { e.AddArg.Execute(null); e.Args.Last().Name = k; e.Args.Last().Value = v; }
            e.Ok.Execute(null);
        });

    [Fact]
    public async Task Scenarios_are_edited_in_a_list_and_fire_in_order()
    {
        var (session, shell, ui, d) = await Open();
        await using (session) using (d)
        {
            var page = Pick(shell, "hello");
            Assert.Contains("fires the first trigger", page.SimulateSummary);

            ui.Answers.Enqueue(d =>
            {
                var list = (ScenariosDialog)d;
                AddScenario(ui, "Mod", "ModMan", "!hello", mod: true);
                list.Add.Execute(null);
                AddScenario(ui, "Viewer", "Vee", "!hello");
                list.Add.Execute(null);
                AddScenario(ui, "Off", "Nobody", "!hello");
                list.Add.Execute(null);
                list.Rows.Last().Enabled = false;
                list.Rows[1].BuildMenu().Click("Move up");
                Assert.Equal("Viewer", list.Rows[0].Name);
                list.ModeInOrder = true;
                list.Ok.Execute(null);
            });
            page.EditScenarios.Execute(null);

            var r = session.Host.Runtime.Find("hello")!;
            Assert.Equal(new[] { "Viewer", "Mod", "Off" }, r.Scenarios!.Select(x => x.Name).ToArray());
            Assert.Equal(SimulateMode.InOrder, r.SimulateMode);
            Assert.Contains("In order, 2 of 3", page.SimulateSummary);

            // In order: Viewer, Mod, Viewer again. The turned-off one never fires.
            var fired = new List<string>();
            for (var i = 0; i < 3; i++) fired.Add(page.NextScenario()!.Name);
            Assert.Equal(new[] { "Viewer", "Mod", "Viewer" }, fired.ToArray());

            await page.Simulate.ExecuteAsync();
            Assert.Contains("Simulated", page.LastResult);
            Assert.True(Make.HasActivity(session.Host.Activity, "Hi Mod"));
        }
    }

    [Fact]
    public async Task Random_mode_only_picks_enabled_scenarios()
    {
        var (session, shell, _, d) = await Open();
        await using (session) using (d)
        {
            var r = session.Host.Runtime.Find("hello")!;
            r.Scenarios = new() { new SimScenario { Name = "A" }, new SimScenario { Name = "B" }, new SimScenario { Name = "C", Enabled = false } };
            r.SimulateMode = SimulateMode.Random;
            session.Host.Store.Save(r);
            session.Host.ReloadRecipes();
            var page = Pick(shell, "hello");
            var seen = Enumerable.Range(0, 40).Select(_ => page.NextScenario()!.Name).Distinct().OrderBy(x => x).ToArray();
            Assert.Equal(new[] { "A", "B" }, seen);
        }
    }

    [Fact]
    public async Task Scenario_data_fills_event_variables()
    {
        var (session, _, _, d) = await Open();
        await using (session) using (d)
        {
            var r = session.Host.Runtime.Find("raid-thanks")!;
            r.Steps.Add(new Step { Kind = "log", Args = { ["message"] = "raid of %viewers% by %user%" } });
            var result = await session.Host.Runtime.SimulateAsync("raid-thanks", new SimScenario { Trigger = "raid", User = "BigStreamer", Args = { ["viewers"] = "250" } });
            Assert.True(result.Success, result.Error);
            Assert.True(Make.HasActivity(session.Host.Activity, "raid of 250 by BigStreamer"));

            var cmd = await session.Host.Runtime.SimulateAsync("hello", new SimScenario { User = "Bo", Message = "!hello world", Roles = { "moderator" }, Args = { ["x"] = "7" } });
            Assert.True(cmd.Success, cmd.Error);
        }
    }

    [Fact]
    public async Task Simulations_change_stats_only_when_allowed()
    {
        var (session, shell, ui, d) = await Open();
        await using (session) using (d)
        {
            var viewer = new Core.Points.ViewerKey("twitch", "sim-bob");
            await session.Host.Runtime.SimulateAsync("earn-for-chatting", new SimScenario { User = "Bob", Message = "hi" });
            Assert.Equal(0, session.Host.Points.Get(viewer, "cogCoins"));

            var page = Pick(shell, "earn-for-chatting");
            ui.Answers.Enqueue(dlg => { ((ScenariosDialog)dlg).AffectStats = true; dlg.Ok.Execute(null); });
            page.EditScenarios.Execute(null);
            Assert.True(session.Host.Runtime.SimulationsAffectStats);

            await session.Host.Runtime.SimulateAsync("earn-for-chatting", new SimScenario { User = "Bob", Message = "hi" });
            Assert.True(session.Host.Points.Get(viewer, "cogCoins") > 0);

            // The setting is remembered.
            var again = new ShellViewModel(session, new FakeShell());
            Assert.True(again.Recipes.GetAffectStats!());
        }
    }

    [Fact]
    public async Task Trigger_menu_simulates_one_recipe_or_everyone_on_it()
    {
        var (session, shell, _, d) = await Open();
        await using (session) using (d)
        {
            // A second recipe on the same raid trigger.
            var other = Make.Command("raid-two", "!unused", Make.Step("log", ("message", "second raid recipe ran")));
            other.Triggers[0] = new Trigger { Kind = TriggerKind.Event, Type = "raid" };
            session.Host.Store.Save(other);
            session.Host.ReloadRecipes();

            var page = Pick(shell, "raid-thanks");
            var raid = page.Triggers.Single(t => t.Trigger.Type == "raid");
            raid.BuildMenu().Click("Simulate this trigger");
            await Until(() => page.LastResult?.Contains("raid-thanks") == true || page.LastResult?.Contains("Thank raiders") == true);
            Assert.False(Make.HasActivity(session.Host.Activity, "second raid recipe ran"));

            raid.BuildMenu().Click("Simulate everything on this trigger");
            await Until(() => page.LastResult?.Contains("recipe(s) ran") == true);
            Assert.Contains("2 recipe(s) ran", page.LastResult);
            Assert.True(Make.HasActivity(session.Host.Activity, "second raid recipe ran"));
        }
    }

    [Fact]
    public async Task Simulated_chat_runs_matching_recipes_skips_the_rest_and_shows_in_Chat()
    {
        var (session, shell, _, d) = await Open();
        await using (session) using (d)
        {
            await session.Host.SimulateChatAsync("Tester", "!hello");
            await session.Host.Runtime.DrainAsync();
            Assert.Contains(session.Host.Runtime.History.Recent(), r => r.RecipeName == "Say hello");
            Assert.Contains(session.Host.Runtime.History.Recent(), r => r.RecipeName == "Earn Cog Coins for chatting");
            Assert.True(Make.HasActivity(session.Host.Activity, "Hi Tester, welcome in!"));
            Assert.Contains(shell.Chat.Messages, m => m.Text == "!hello" && m.IsSimulated);

            await session.Host.SimulateChatAsync("Rando", "!brb");
            await session.Host.Runtime.DrainAsync();
            Assert.Contains(session.Host.Activity.Snapshot(), e => e.Category == "recipe.skip" && e.Message.Contains("needs role moderator"));

            var over = session.Host.Runtime.Find("brb-over")!;
            var timer = await session.Host.Runtime.SimulateTriggerAsync("brb-over", over.Triggers[0]);
            Assert.True(timer.Success, timer.Error);
            Assert.True(Make.HasActivity(session.Host.Activity, "And we're back!"));

            var gift = new Trigger { Kind = TriggerKind.Event, Source = "twitch", Type = EventTypes.GiftSubscription };
            Assert.Empty(await session.Host.SimulateEveryoneAsync(gift));
        }
    }

    [Fact]
    public async Task Simulate_button_and_menus_run_the_recipe_steps()
    {
        var (session, shell, _, d) = await Open();
        await using (session) using (d)
        {
            var recipe = Make.Command("sim-steps", "!simsteps",
                Make.Step("chat.send", ("text", "Simulated hello %user%")),
                Make.Step("log", ("message", "Wrote from simulate")));
            session.Host.Store.Save(recipe);
            session.Host.ReloadRecipes();

            var page = Pick(shell, recipe.Id);
            await page.Simulate.ExecuteAsync();
            Assert.Contains("ran 2 step(s)", page.LastResult);
            Assert.True(Make.HasActivity(session.Host.Activity, "Wrote from simulate"));
            Assert.True(Make.HasActivity(session.Host.Activity, "Simulated hello"));
            await Until(() => shell.Chat.Messages.Any(m => m.Text.Contains("Simulated hello") && m.IsSimulated));

            // Right-click the recipe: Simulate.
            var beforeRecipe = session.Host.Activity.Snapshot().Count(e => e.Message.Contains("Wrote from simulate"));
            page.Items.Single(r => r.Id == recipe.Id).BuildMenu().Click("Simulate");
            await Until(() => session.Host.Activity.Snapshot().Count(e => e.Message.Contains("Wrote from simulate")) > beforeRecipe);
            Assert.Contains("ran 2 step(s)", page.LastResult);

            // Right-click the trigger: Simulate this trigger.
            var beforeTrigger = session.Host.Activity.Snapshot().Count(e => e.Message.Contains("Wrote from simulate"));
            page.Triggers.Single().BuildMenu().Click("Simulate this trigger");
            await Until(() => session.Host.Activity.Snapshot().Count(e => e.Message.Contains("Wrote from simulate")) > beforeTrigger);
            Assert.Contains("ran 2 step(s)", page.LastResult);
        }
    }

    [Fact]
    public async Task A_simulated_OBS_step_says_what_it_would_do_and_sends_no_command()
    {
        var (session, _, _, d) = await Open();
        await using (session) using (d)
        {
            var recipe = Make.Command("sim-obs", "!simobs", Make.Step("obs.scene", ("scene", "Game")));
            session.Host.Store.Save(recipe);
            session.Host.ReloadRecipes();

            var result = await session.Host.Runtime.SimulateAsync(recipe.Id, new SimScenario { Message = "!simobs" });
            Assert.True(result.Success, result.Error);
            Assert.Equal(1, result.StepsRun);
            Assert.True(Make.HasActivity(session.Host.Activity, "[simulated] would Switch scene"));
            Assert.True(Make.HasActivity(session.Host.Activity, "scene Game"));
        }
    }
}
