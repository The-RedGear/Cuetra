using Cuetra.Core.Recipes;
using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

/// <summary>The Commands page and its command editor, against a real host and the starter recipes.</summary>
public class CommandsPageTests
{
    static CommandsViewModel Page(ShellViewModel shell) =>
        (CommandsViewModel)shell.Nav.Single(n => n.Title == "Triggers").Children.Single(c => c.Title == "Commands").Page!;

    static void Click(IReadOnlyList<MenuEntry>? menu, params string[] path) => menu!.Find(path)!.Command!.Execute(null);

    [Fact]
    public async Task New_command_makes_a_recipe_for_it_with_everything_the_editor_set()
    {
        var (session, shell, ui, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var page = Page(shell);
            ui.Answers.Enqueue(dlg =>
            {
                var e = (CommandEditorDialog)dlg;
                Assert.Equal(CommandEditorDialog.NewRecipe, e.Recipe);
                e.Name = "Lurk";
                e.Commands = "!lurk\n!afk";
                e.Group = "Fun";
                e.GlobalCooldown = "soon";
                e.Ok.Execute(null);
                Assert.Contains("whole number of seconds", e.Error);
                e.GlobalCooldown = "30";
                e.UserCooldown = "120";
                e.Permissions.Single(p => p.Name == "Subscribers").Picked = true;
                e.Users = "@gromit, wallace";
                e.Platforms.Single(p => p.Id == "twitch").On = true;
                e.Ok.Execute(null);
                Assert.Null(e.Error);
            });
            page.NewCommand.Execute(null);

            await PresentationTests.Until(() => page.Items.Any(r => r.Command == "!lurk"));
            var row = page.Items.Single(r => r.Command == "!lurk");
            Assert.Equal(("Lurk", "Fun", "30s, 2m each", "Twitch"), (row.Title, row.Group, row.Cooldown, row.Platform));
            Assert.Equal("Subscribers and 2 more", row.Roles);
            var recipe = session.Host.Runtime.Find(row.RecipeId)!;
            Assert.True(recipe.Enabled);
            Assert.Equal("Lurk", recipe.Name);
            var t = recipe.Triggers.Single();
            Assert.Equal(new[] { "!afk" }, t.Aliases);
            Assert.Equal(new[] { "gromit", "wallace" }, t.Options!.Users);
            Assert.Equal("twitch", t.Source);
        }
    }

    [Fact]
    public async Task The_tester_says_what_a_chat_line_would_match_and_a_taken_command_is_refused()
    {
        var (session, shell, ui, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var page = Page(shell);
            CommandEditorDialog? seen = null;
            ui.Answers.Enqueue(dlg =>
            {
                var e = seen = (CommandEditorDialog)dlg;
                e.Commands = "buy followers\ncheap viewers";
                e.LocationIndex = 2; // Anywhere
                e.TryLine = "hey want cheap viewers? dm me";
                Assert.True(e.TryMatched);
                Assert.Equal("Runs it (cheap viewers). %rawInput% is \"? dm me\".", e.TryResult);
                e.TryLine = "hello there";
                Assert.False(e.TryMatched);

                e.Commands = "!HI";   // Say hello already answers !hi
                e.Ok.Execute(null);
                Assert.Equal("!HI is already a command of Say hello. Pick another word, or turn one of them off.", e.Error);
                e.Cancel.Execute(null);
            });
            page.NewCommand.Execute(null);
            Assert.NotNull(seen);
            Assert.DoesNotContain(page.Items, r => r.Command == "!HI");
        }
    }

    [Fact]
    public async Task Editing_moves_a_command_to_another_recipe_and_the_menus_turn_off_rename_and_delete()
    {
        var (session, shell, ui, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var page = Page(shell);
            var coins = page.Items.Single(r => r.Command == "!coins");
            var target = session.Host.Runtime.Recipes.First(r => r.Id != coins.RecipeId && r.Triggers.All(t => t.Command != "!coins"));
            ui.Answers.Enqueue(dlg => { var e = (CommandEditorDialog)dlg; e.Recipe = target.Name; e.Group = "Points"; e.Ok.Execute(null); });
            page.Edit.Execute(coins);
            await PresentationTests.Until(() => page.Items.Single(r => r.Command == "!coins").RecipeId == target.Id);
            Assert.DoesNotContain(session.Host.Runtime.Find(coins.RecipeId)!.Triggers, t => t.Command == "!coins");

            page.Toggle.Execute(page.Items.Single(r => r.Command == "!coins"));
            await PresentationTests.Until(() => !page.Items.Single(r => r.Command == "!coins").On);

            ListHeaderRow Bar(string name) => page.List.Rows.OfType<ListHeaderRow>().Single(h => h.Key == name);
            Click(Bar("Points").BuildMenu(), "Rename...");   // no answer queued: cancelled, nothing changes
            ui.Answers.Enqueue(dlg => { ((PromptDialog)dlg).Text = "Cog Coins"; dlg.Ok.Execute(null); });
            Click(Bar("Points").BuildMenu(), "Rename...");
            await PresentationTests.Until(() => page.Items.Single(r => r.Command == "!coins").Group == "Cog Coins");

            ui.Answers.Enqueue(dlg => dlg.Ok.Execute(null));
            Click(page.MenuFor(page.Items.Single(r => r.Command == "!coins")), "Delete command...");
            await PresentationTests.Until(() => page.Items.All(r => r.Command != "!coins"));
            Assert.NotNull(session.Host.Runtime.Find(target.Id));   // the recipe stays
            Assert.NotNull(page.ListMenu("commands")!.Find("New command..."));
        }
    }

    [Fact]
    public async Task The_used_pill_sets_the_count_and_any_recipe_can_read_it_by_name()
    {
        var (session, shell, ui, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var host = session.Host;
            var twitch = new FakeConnection();
            host.Chat.Register(twitch);
            host.Runtime.Load(new[]
            {
                Make.Command("burp", "!burp", Make.Step("chat.send", ("text", "burp %counter%"))),
                Make.Command("reader", "!read", Make.Step("chat.send", ("text", "burps so far %counter.burp%"))),
            });
            var page = Page(shell);
            page.Refresh();
            Assert.False(page.Items.Single(r => r.Command == "!burp").WasUsed);

            ui.Answers.Enqueue(dlg =>
            {
                var c = (CounterDialog)dlg;
                Assert.Equal("%counter.burp%", c.Anywhere);
                c.Count = "-3"; c.Ok.Execute(null);
                Assert.False(c.Accepted);           // refused, still open
                c.Count = "41"; c.Ok.Execute(null);
            });
            page.EditCount.Execute(page.Items.Single(r => r.Command == "!burp"));
            var row = page.Items.Single(r => r.Command == "!burp");
            Assert.Equal(41, row.Used);
            Assert.True(row.WasUsed);

            await host.Chat.IngestAsync(Make.Chat("ava", "!burp"));
            await host.Runtime.DrainAsync();
            Assert.Equal("burp 42", twitch.Sent.Last().Text);
            await host.Chat.IngestAsync(Make.Chat("bob", "!read"));
            await host.Runtime.DrainAsync();
            Assert.Equal("burps so far 42", twitch.Sent.Last().Text);
        }
    }

    [Fact]
    public async Task Simulate_runs_every_recipe_that_answers_the_command_or_just_one_and_sends_nothing()
    {
        var (session, shell, ui, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var host = session.Host;
            var twitch = new FakeConnection();
            host.Chat.Register(twitch);
            var alias = Make.Command("b", "!hi", Make.Step("log", ("message", "second one ran")));
            alias.Name = "Second";
            alias.Triggers[0].Command = "!yo";
            alias.Triggers[0].Aliases = new() { "!hi" };
            var first = Make.Command("a", "!hi", Make.Step("chat.send", ("text", "hello %user%")));
            first.Name = "First";
            host.Runtime.Load(new[] { first, alias, Make.Command("c", "!other", Make.Step("log", ("message", "other ran"))) });
            var page = Page(shell);
            page.Refresh();
            var row = page.Items.First(r => r.Command == "!hi");

            var menu = page.MenuFor(row);
            Assert.Equal(new[] { "First", "Second" }, menu!.Find("Simulate")!.Children!.Skip(2).Select(m => m.Header));
            Click(menu, "Simulate", "Simulate all (2)");
            await PresentationTests.Until(() => page.Message?.StartsWith("Simulated !hi") == true);
            Assert.Contains("First, Second", page.Message);
            Assert.True(Make.HasActivity(host.Activity, "second one ran"));
            Assert.False(Make.HasActivity(host.Activity, "other ran"));
            Assert.Empty(twitch.Sent);                       // simulated: nothing went to chat

            Click(page.MenuFor(row), "Simulate", "Second");
            await PresentationTests.Until(() => page.Message == "Simulated !hi: Second. See Activity for what each step would do.");
            Assert.Equal(0, page.Items.First(r => r.Command == "!hi").Used);   // simulating does not count a use
        }
    }

    [Fact]
    public async Task The_editor_takes_command_tokens_one_match_choice_and_groups_as_chips()
    {
        var (session, shell, ui, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var page = Page(shell);
            ui.Answers.Enqueue(dlg =>
            {
                var e = (CommandEditorDialog)dlg;
                Assert.Equal(new[] { "Options", "Cooldown" }, e.Tabs);   // one platform on: no Platforms tab
                e.NewToken = "!lb";
                e.AddToken.Execute(null);
                e.NewToken = "!best, !leaders";
                e.AddToken.Execute(null);
                e.RemoveToken.Execute("!leaders");
                Assert.Equal(new[] { "!lb", "!best" }, e.Tokens);
                e.MatchIndex = 2;                                         // Words, anywhere
                Assert.Equal((0, 2), (e.ModeIndex, e.LocationIndex));

                Assert.Equal(0, e.Who);
                Assert.False(e.ShowPicks);
                Click(e.ListMenu("command.groups"), "VIPs");              // picking a group means Only them
                Assert.Equal(1, e.Who);
                ui.Answers.Enqueue(p => { ((PromptDialog)p).Text = "Regulars"; p.Ok.Execute(null); });
                Click(e.ListMenu("command.groups"), "New group...");
                Assert.Equal(new[] { "VIPs", "Regulars" }, e.Picks);
                e.Unpick.Execute("VIPs");
                e.Who = 2;                                                // Everyone except
                e.KeepCounters = true;
                e.NewToken = "!leaderboard";                              // typed, never added: Save keeps it
                e.Ok.Execute(null);
                Assert.Null(e.Error);
            });
            page.NewCommand.Execute(null);

            var t = session.Host.Runtime.Recipes.SelectMany(r => r.Triggers).Single(x => x.Command == "!lb");
            Assert.Equal(new[] { "!best", "!leaderboard" }, t.Aliases);
            Assert.Equal(CommandLocation.Anywhere, t.Location);
            Assert.True(t.Options!.Deny);
            Assert.Equal(new[] { "Regulars" }, t.Options.Groups);
            Assert.True(t.Options.PersistCounter && t.Options.PersistUserCounter);
            Assert.NotNull(session.Host.Groups.Find("Regulars"));        // the viewer group was made too

            ui.Answers.Enqueue(dlg =>
            {
                var e = (CommandEditorDialog)dlg;
                e.Who = 0;                                                // Everyone: the picks are dropped on save
                e.Ok.Execute(null);
            });
            page.Edit.Execute(page.Items.Single(r => r.Command == "!lb"));
            t = session.Host.Runtime.Recipes.SelectMany(r => r.Triggers).Single(x => x.Command == "!lb");
            Assert.False(t.Options!.Deny);
            Assert.Empty(t.Options.Groups);
        }
    }

    [Fact]
    public async Task Platforms_that_are_off_are_hidden_and_a_saved_choice_for_one_is_kept()
    {
        var (session, shell, ui, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var page = Page(shell);
            var settings = shell.Settings;
            Assert.False(page.ShowPlatform);
            Assert.False(session.Platforms.Set("twitch", false));         // the last one stays on
            settings.Platforms.Single(p => p.Id == "youtube").On = true;
            Assert.True(page.ShowPlatform);
            Assert.True(File.ReadAllText(Path.Combine(session.Host.Paths.Root, "preferences.json")).Contains("youtube"));

            ui.Answers.Enqueue(dlg =>
            {
                var e = (CommandEditorDialog)dlg;
                Assert.Equal(3, e.Tabs.Count);
                Assert.Equal(new[] { "twitch", "youtube" }, e.Platforms.Select(p => p.Id));
                e.Commands = "!yt";
                e.Platforms.Single(p => p.Id == "youtube").On = true;
                e.Ok.Execute(null);
            });
            page.NewCommand.Execute(null);

            settings.Platforms.Single(p => p.Id == "youtube").On = false;
            Assert.True(session.Platforms.Hides("YouTube"));
            ui.Answers.Enqueue(dlg =>
            {
                var e = (CommandEditorDialog)dlg;
                Assert.Equal(new[] { "twitch" }, e.Platforms.Select(p => p.Id));
                e.Ok.Execute(null);
            });
            page.Edit.Execute(page.Items.Single(r => r.Command == "!yt"));
            Assert.Equal("youtube", session.Host.Runtime.Recipes.SelectMany(r => r.Triggers).Single(x => x.Command == "!yt").Source);
        }
    }

    [Fact]
    public async Task A_new_category_stays_empty_until_a_command_is_added_here()
    {
        var (session, shell, ui, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var page = Page(shell);
            ui.Answers.Enqueue(dlg => { ((PromptDialog)dlg).Text = "Sound effects"; dlg.Ok.Execute(null); });
            Click(page.ListMenu("commands"), "New category...");
            var bar = page.List.Rows.OfType<ListHeaderRow>().Single(h => h.Key == "Sound effects");
            Assert.Equal("0 commands", bar.CountText);

            ui.Answers.Enqueue(dlg => { var e = (CommandEditorDialog)dlg; Assert.Equal("Sound effects", e.Group); e.Commands = "!burp"; e.Ok.Execute(null); });
            Click(bar.BuildMenu(), "Add command here...");
            await PresentationTests.Until(() => page.Items.Any(r => r.Command == "!burp"));
            Assert.Equal("Sound effects", page.Items.Single(r => r.Command == "!burp").Group);
            Assert.True(File.Exists(Path.Combine(d.Paths.Recipes, "_command-groups.json")));
            Assert.Empty(session.Host.Store.LoadAll().Problems);           // not read as a recipe
        }
    }

    [Fact]
    public async Task The_recipe_trigger_editor_keeps_what_the_commands_page_set()
    {
        var (session, shell, ui, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var hello = session.Host.Runtime.Recipes.Single(r => r.Triggers.Any(t => t.Command == "!hello"));
            var trigger = hello.Triggers.First(t => t.Command == "!hello");
            (trigger.Name, trigger.Group, trigger.Icon, trigger.Color) = ("Greeting", "Fun", "wave", "#4CC38A");
            trigger.Cooldown = new Cooldown { GlobalSeconds = 10 };
            var editor = new TriggerEditorDialog(trigger, Catalog.TriggerFor(trigger), new EditorChoices(Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>()), isNew: false);
            editor.Aliases = "!hi, !hey there";
            editor.Ok.Execute(null);
            var t = editor.Result!;
            Assert.Equal(("Greeting", "Fun", "wave", "#4CC38A", 10), (t.Name, t.Group, t.Icon, t.Color, t.Cooldown!.GlobalSeconds));
            Assert.Equal(new[] { "!hi", "!hey there" }, t.Aliases);
        }
    }
}
