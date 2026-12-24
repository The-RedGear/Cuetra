using Cuetra.Core.Recipes;
using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

/// <summary>The Commands page and its command editor, against a real host and the starter recipes.</summary>
public class CommandsPageTests
{
    static CommandsViewModel Page(ShellViewModel shell) =>
        (CommandsViewModel)shell.Nav.Single(n => n.Title == "Recipes").Children.Single(c => c.Title == "Commands").Page!;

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
                Assert.Equal("Matches \"cheap viewers\". %rawInput% would be \"? dm me\".", e.TryResult);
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

            Click(page.ListMenu("group:Points"), "Rename group...");   // no answer queued: cancelled, nothing changes
            ui.Answers.Enqueue(dlg => { ((PromptDialog)dlg).Text = "Cog Coins"; dlg.Ok.Execute(null); });
            Click(page.ListMenu("group:Points"), "Rename group...");
            await PresentationTests.Until(() => page.Items.Single(r => r.Command == "!coins").Group == "Cog Coins");

            ui.Answers.Enqueue(dlg => dlg.Ok.Execute(null));
            Click(page.MenuFor(page.Items.Single(r => r.Command == "!coins")), "Delete command...");
            await PresentationTests.Until(() => page.Items.All(r => r.Command != "!coins"));
            Assert.NotNull(session.Host.Runtime.Find(target.Id));   // the recipe stays
            Assert.NotNull(page.ListMenu("commands")!.Find("New command..."));
        }
    }

    [Fact]
    public async Task New_group_starts_with_its_first_command_and_a_cancelled_one_says_why_it_is_not_there()
    {
        var (session, shell, ui, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var page = Page(shell);
            ui.Answers.Enqueue(dlg => { ((PromptDialog)dlg).Text = "Sound effects"; dlg.Ok.Execute(null); });
            ui.Answers.Enqueue(dlg => { var e = (CommandEditorDialog)dlg; Assert.Equal("Sound effects", e.Group); e.Commands = "!burp"; e.Ok.Execute(null); });
            Click(page.ListMenu("commands"), "New group...");
            await PresentationTests.Until(() => page.Items.Any(r => r.Command == "!burp"));
            Assert.Equal("Sound effects", page.Items.Single(r => r.Command == "!burp").Group);

            ui.Answers.Enqueue(dlg => { ((PromptDialog)dlg).Text = "Empty one"; dlg.Ok.Execute(null); });
            page.NewGroupCommand.Execute(null);   // the command editor is cancelled
            Assert.StartsWith("No group Empty one yet", page.Message);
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
