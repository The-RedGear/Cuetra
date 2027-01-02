using Cuetra.Presentation;
using Cuetra.Twitch;
using static Cuetra.Core.Tests.PresentationTests;

namespace Cuetra.Core.Tests;

public class RecipeMenuTests
{
    static void Type(FakeShell ui, string text) => ui.Answers.Enqueue(d =>
    {
        ((PromptDialog)d).Text = text;
        d.Ok.Execute(null);
    });

    static void Yes(FakeShell ui) => ui.Answers.Enqueue(d => d.Ok.Execute(null));

    [Fact]
    public async Task Recipes_list_is_grouped_and_groups_fold()
    {
        var (session, shell, _, d) = await Open();
        await using (session) using (d)
        {
            var page = shell.Recipes;
            var headers = page.Rows.OfType<RecipeGroupRow>().Select(h => h.Name).ToList();
            Assert.Equal(new[] { "Alerts", "Chat commands", "Points", "Timers" }, headers.OrderBy(h => h).ToArray());
            var points = page.Rows.OfType<RecipeGroupRow>().Single(h => h.Name == "Points");
            Assert.Equal(4, points.Count);

            points.Toggle.Execute(null);
            Assert.True(points.IsCollapsed);
            Assert.DoesNotContain(page.Rows.OfType<RecipeRow>(), r => r.Id == "coins");
            Assert.Contains(page.Items, r => r.Id == "coins");

            // Folding is remembered in _groups.json.
            session.Host.ReloadRecipes();
            Assert.True(page.Rows.OfType<RecipeGroupRow>().Single(h => h.Name == "Points").IsCollapsed);

            page.ExpandAll.Execute(null);
            Assert.Contains(page.Rows.OfType<RecipeRow>(), r => r.Id == "coins");
        }
    }

    [Fact]
    public async Task Right_click_moves_groups_and_queues_and_toggles()
    {
        var (session, shell, ui, d) = await Open();
        await using (session) using (d)
        {
            var page = shell.Recipes;
            RecipeRow Row(string id) => page.Items.Single(r => r.Id == id);

            Row("hello").BuildMenu().Click("Category", "Alerts");
            Assert.Equal("Alerts", session.Host.Runtime.Find("hello")!.Group);

            Type(ui, "Mod tools");
            Row("hello").BuildMenu().Click("Category", "New category...");
            Assert.Equal("Mod tools", session.Host.Runtime.Find("hello")!.Group);
            Assert.Contains(page.Rows.OfType<RecipeGroupRow>(), h => h.Name == "Mod tools");

            Type(ui, "alerts");
            Row("hello").BuildMenu().Click("Queue", "New queue...");
            Assert.Equal("alerts", session.Host.Runtime.Find("hello")!.Queue);
            Assert.Contains(session.Host.Runtime.QueueDefinitions, q => q.Name == "alerts");
            Assert.True(Row("hello").BuildMenu().Find("Queue", "alerts")!.IsChecked == true);

            Row("hello").BuildMenu().Click("Enabled");
            Assert.False(session.Host.Runtime.Find("hello")!.Enabled);
            Row("hello").BuildMenu().Click("Log skips to Activity");
            Assert.False(session.Host.Runtime.Find("hello")!.LogSkips);

            Row("hello").BuildMenu().Click("Copy recipe id");
            Assert.Equal("hello", ui.Clipboard);
        }
    }

    [Fact]
    public async Task Add_duplicate_and_delete_from_the_menu()
    {
        var (session, shell, ui, d) = await Open();
        await using (session) using (d)
        {
            var page = shell.Recipes;
            ui.Answers.Enqueue(dlg => { ((NewRecipeDialog)dlg).Name = "Shout out"; dlg.Ok.Execute(null); });
            page.Items.Single(r => r.Id == "hello").BuildMenu().Click("Add recipe...");
            var made = session.Host.Runtime.Find("shout-out");
            Assert.NotNull(made);
            Assert.Equal("Chat commands", made!.Group);
            Assert.Equal("shout-out", page.Selected!.Id);

            page.Selected.BuildMenu().Click("Duplicate");
            Assert.NotNull(session.Host.Runtime.Find("shout-out-copy"));

            // Cancelled: nothing happens.
            page.Items.Single(r => r.Id == "shout-out-copy").BuildMenu().Click("Delete...");
            Assert.NotNull(session.Host.Runtime.Find("shout-out-copy"));

            Yes(ui);
            page.Items.Single(r => r.Id == "shout-out-copy").BuildMenu().Click("Delete...");
            Assert.Null(session.Host.Runtime.Find("shout-out-copy"));
            Assert.Single(Directory.GetFiles(Path.Combine(d.Paths.Backups, "Deleted")));
        }
    }

    [Fact]
    public async Task Edit_dialog_saves_settings_and_rejects_bad_input()
    {
        var (session, shell, ui, d) = await Open();
        await using (session) using (d)
        {
            var page = shell.Recipes;
            ui.Answers.Enqueue(dlg =>
            {
                var e = (RecipeEditorDialog)dlg;
                e.Color = "red";
                e.Ok.Execute(null);
                Assert.False(e.Accepted);
                Assert.Contains("#FF6B4A", e.Error);

                e.Name = "Say hi";
                e.Group = "Greetings";
                e.PickColor.Execute("#3BA7FF");
                e.PickIcon.Execute("star");
                e.GlobalCooldown = "15";
                e.Ok.Execute(null);
            });
            page.Items.Single(r => r.Id == "hello").BuildMenu().Click("Edit...");

            var r = session.Host.Runtime.Find("hello")!;
            Assert.Equal("Say hi", r.Name);
            Assert.Equal("Greetings", r.Group);
            Assert.Equal("#3BA7FF", r.Color);
            Assert.Equal("star", r.Icon);
            Assert.Equal(15, r.Cooldown!.GlobalSeconds);
            Assert.Contains(page.Rows.OfType<RecipeGroupRow>(), h => h.Name == "Greetings");
        }
    }

    [Fact]
    public async Task Group_menu_renames_colors_and_deletes()
    {
        var (session, shell, ui, d) = await Open();
        await using (session) using (d)
        {
            var page = shell.Recipes;
            RecipeGroupRow Header(string n) => page.Rows.OfType<RecipeGroupRow>().Single(h => h.Name == n);

            Type(ui, "Economy");
            Header("Points").BuildMenu().Click("Rename...");
            Assert.Equal("Economy", session.Host.Runtime.Find("coins")!.Group);

            // One Icon and color line, no separate Color submenu; it shows the current look.
            Assert.Null(Header("Economy").BuildMenu().Find("Color"));
            ui.Answers.Enqueue(dlg =>
            {
                var look = (LookDialog)dlg;
                look.PickColor.Execute("#4CC38A");
                Assert.True(look.ColorChoices.Single(c => c.Name == "Green").IsSelected);
                look.Ok.Execute(null);
            });
            Header("Economy").BuildMenu().Click("Icon and color...");
            Assert.Equal("#4CC38A", Header("Economy").Color);
            var line = Header("Economy").BuildMenu().Find("Icon and color...")!;
            Assert.True(line.IsLook);
            Assert.Equal("#4CC38A", line.LookColor);

            // Only the switch that would change something is offered.
            Assert.Null(Header("Economy").BuildMenu().Find("Turn all on"));
            Header("Economy").BuildMenu().Click("Turn all off");
            Assert.False(session.Host.Runtime.Find("coins")!.Enabled);
            Assert.Null(Header("Economy").BuildMenu().Find("Turn all off"));
            Assert.NotNull(Header("Economy").BuildMenu().Find("Turn all on"));

            Header("Economy").BuildMenu().Click("Delete category");
            Assert.Null(session.Host.Runtime.Find("coins")!.Group);
            Assert.Contains(page.Rows.OfType<RecipeGroupRow>(), h => h.Name == "No category");
        }
    }

    [Fact]
    public async Task Add_to_export_opens_export_with_that_recipe_picked()
    {
        var (session, shell, _, d) = await Open();
        await using (session) using (d)
        {
            shell.Recipes.Items.Single(r => r.Id == "top").BuildMenu().Click("Add to export");
            Assert.Same(shell.Export, shell.Current);
            Assert.Equal(new[] { "top" }, shell.Export.Items.Where(i => i.Picked).Select(i => i.Id).ToArray());
        }
    }

    [Fact]
    public async Task Other_pages_have_row_menus()
    {
        var (session, shell, ui, d) = await Open();
        await using (session) using (d)
        {
            var timers = shell.Timers;
            var brb = timers.Items.Single(t => t.Id == "brb");
            timers.MenuFor(brb)!.Click("Start");
            Assert.True(session.Host.Timers.All().Single(t => t.Id == "brb").State == Core.Timers.TimerState.Running);
            timers.MenuFor(brb)!.Click("Copy timer id");
            Assert.Equal("brb", ui.Clipboard);

            var commands = (CommandsViewModel)shell.Find("Commands").Page;
            commands.MenuFor(commands.Items.Single(c => c.Command == "!hello"))!.Click("Copy command");
            Assert.Equal("!hello", ui.Clipboard);
            Assert.Null(commands.MenuFor("not a row"));
        }
    }
}

public class VariablesPageTests
{
    [Fact]
    public async Task Variables_window_lists_edits_and_previews()
    {
        var (session, shell, ui, d) = await Open();
        await using (session) using (d)
        {
            shell.OpenVariables.Execute(null);
            Assert.Contains("Cuetra Variables", ui.Windows);
            var page = shell.Variables;
            Assert.Equal(3, page.Kinds.Count);

            page.NewName = "%global.deaths%";
            page.NewValue = "4";
            page.AddGlobal.Execute(null);
            await Until(() => page.Globals.Any(g => g.Name == "deaths"));
            Assert.Equal("%global.deaths%", page.Globals.Single().Usage);
            Assert.Equal("whole number", page.Globals.Single().Type);
            Assert.Equal("Remembered (1)", page.RememberedTab);
            Assert.Equal("Until restart (0)", page.TemporaryTab);
            Assert.Equal("Hi Alice! Deaths so far: 4", page.TryResult);

            page.TryText = "%usr% died";
            Assert.Contains("%usr%", page.TryMissing);

            var row = page.Globals.Single();
            ui.Answers.Enqueue(dlg => { ((PromptDialog)dlg).Text = "10"; dlg.Ok.Execute(null); });
            row.BuildMenu().Click("Change value...");
            Assert.Equal("10", session.Host.Variables.GetGlobal("deaths")!.Value);

            page.Globals.Single().BuildMenu().Click("Remember after restart");
            Assert.False(session.Host.Variables.GetGlobal("deaths")!.Remembered);
            await Until(() => page.Globals.Count == 0); // it moved to the Until restart tab
            page.Tab = 1;
            Assert.Equal("Until restart (1)", page.TemporaryTab);
            Assert.False(page.NewRemembered); // Add on this tab makes one that starts over

            page.Globals.Single().BuildMenu().Click("Delete");
            await Until(() => page.Globals.Count == 0);

            page.NewName = "bad name";
            page.AddGlobal.Execute(null);
            Assert.Contains("cannot be a name", page.Message);
        }
    }

    [Fact]
    public async Task User_data_moved_to_settings()
    {
        var (session, shell, _, d) = await Open();
        await using (session) using (d)
        {
            Assert.DoesNotContain(shell.Nav, n => n.Title == "User Data");
            shell.Settings.BrowseUserData.Execute(null);
            Assert.Same(shell.UserData, shell.Current);
        }
    }

    [Fact]
    public async Task Twitch_page_shows_account_cards()
    {
        var (session, shell, _, d) = await Open();
        await using (session) using (d)
        {
            var page = shell.Twitch;
            Assert.False(page.Streamer.SignedIn);
            Assert.Equal("Broadcaster account", page.Streamer.RoleText);
            Assert.Equal("Bot account", page.Bot.RoleText);
            Assert.NotNull(page.Streamer.BuildMenu().Find("Copy sign-in link"));
            var follows = page.Features.Single(f => f.Name == "Follows and Channel Point Rewards");
            Assert.Equal("Sign in as the streamer to get these", follows.Problem);
            Assert.Equal("Sign in", follows.Actions[0].Text);
            Assert.Equal(new[] { "Commands", "Spam filter" }, page.Features.Single(f => f.Name == "Chat and commands").Actions.Select(a => a.Text));
            Assert.Null(page.Features.Single(f => f.Name == "Raids").Problem);  // from chat: no sign-in needed
            Assert.Contains("EventSub starts when you are signed in", page.EventSubText);

            page.Streamer.Account = new TwitchAccount { Login = "redgear", UserId = "1", DisplayName = "RedGear", BroadcasterType = "affiliate", Scopes = { "chat:read" } };
            Assert.Equal("RedGear", page.Streamer.Name);
            Assert.Equal("R", page.Streamer.Initial);
            Assert.Equal("Broadcaster account (Affiliate)", page.Streamer.RoleText);
            Assert.NotNull(page.Streamer.BuildMenu().Find("Log out"));
            Assert.Contains("Recipes speak as RedGear", page.SpeaksAs);
            Assert.Null(page.Features.Single(f => f.Name == "Follows and Channel Point Rewards").Problem);
        }
    }

    [Fact]
    public async Task Twitch_feature_rows_test_their_event_and_start_a_recipe_for_it()
    {
        var (session, shell, ui, d) = await Open();
        await using (session) using (d)
        {
            var page = shell.Twitch;
            FeatureAction Act(string row, string text) => page.Features.Single(f => f.Name == row).Actions.Single(a => a.Text == text);
            int Raiders() => session.Host.Runtime.Recipes.Count(r => r.Triggers.Any(t => t.Type == "raid"));
            var before = Raiders();

            ui.Answers.Enqueue(p => { ((PromptDialog)p).Text = "Raid thanks"; p.Ok.Execute(null); });
            Act("Raids", "New recipe").Command.Execute(null);
            var made = session.Host.Runtime.Recipes.Single(r => r.Name == "Raid thanks");
            Assert.Equal("raid", made.Triggers.Single().Type);
            Assert.Same(shell.Recipes, shell.Current);
            Assert.Equal(before + 1, Raiders());
            Assert.Equal(before == 0 ? "1 recipe" : $"{before + 1} recipes", page.Features.Single(f => f.Name == "Raids").Usage);

            Act("Subs, resubs and gift subs", "Test").Command.Execute(null);
            await Until(() => page.Message?.StartsWith("Simulated a Subscription") == true);
            Assert.DoesNotContain("failed", page.Message);

            Act("Chat and commands", "Spam filter").Command.Execute(null);
            Assert.IsType<SpamFilterViewModel>(shell.Current);
        }
    }
}
