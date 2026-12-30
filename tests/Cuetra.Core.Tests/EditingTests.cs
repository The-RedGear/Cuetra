using Cuetra.Core.Chat;
using Cuetra.Core.Recipes;
using Cuetra.Core.Storage;
using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

/// <summary>Copy, cut, paste, duplicate, delete, undo and redo, and which keys Cuetra takes.</summary>
public class EditingTests
{
    static Step Log(string text) => Make.Step("log", ("message", text));

    static Recipe NewRecipe(string id, params Step[] steps)
    {
        var r = new Recipe { Id = id, Name = id, Triggers = { new Trigger { Kind = TriggerKind.Command, Command = "!" + id } } };
        r.Steps.AddRange(steps);
        return r;
    }

    static RecipesViewModel Page(AppSession session, PresentationTests.FakeShell ui, params Recipe[] recipes)
    {
        foreach (var r in recipes) session.Host.Store.Save(r);
        session.Host.ReloadRecipes();
        return new RecipesViewModel(session, ui);
    }

    static bool Run(RecipesViewModel page, string list, EditKey key, PresentationTests.FakeShell ui, params object[] rows) =>
        Edits.Run(page.EditsFor(list)!, key, rows, ui);

    [Theory]
    [InlineData("C", true, false, EditKey.Copy)]
    [InlineData("X", true, false, EditKey.Cut)]
    [InlineData("V", true, false, EditKey.Paste)]
    [InlineData("D", true, false, EditKey.Duplicate)]
    [InlineData("Delete", false, false, EditKey.Delete)]
    [InlineData("Z", true, false, EditKey.Undo)]
    [InlineData("Y", true, false, EditKey.Redo)]
    [InlineData("Z", true, true, EditKey.Redo)]
    [InlineData("F2", false, false, EditKey.Rename)]
    [InlineData("N", true, false, EditKey.New)]
    [InlineData("Return", false, false, EditKey.Open)]
    public void Each_key_means_its_edit(string key, bool ctrl, bool shift, EditKey expected) =>
        Assert.Equal(expected, Shortcuts.From(key, ctrl, shift, alt: false));

    [Fact]
    public void Other_keys_and_alt_are_not_edits()
    {
        Assert.Null(Shortcuts.From("C", false, false, false));
        Assert.Null(Shortcuts.From("C", true, true, false));
        Assert.Null(Shortcuts.From("C", true, false, true));
        Assert.Null(Shortcuts.From("Delete", false, true, false));
        Assert.Null(Shortcuts.From("K", true, false, false));
        Assert.Contains(Shortcuts.All, l => l.Keys == "Ctrl+Y or Ctrl+Shift+Z");
    }

    [Fact]
    public void Keys_typed_in_a_text_box_are_left_alone()
    {
        foreach (var key in Enum.GetValues<EditKey>())
        {
            Assert.False(Shortcuts.Wants(key, KeyFocus.Typing));
            Assert.True(Shortcuts.Wants(key, KeyFocus.List));
        }
        // On a button, Enter presses the button and Delete does nothing; Undo and New still work.
        Assert.False(Shortcuts.Wants(EditKey.Open, KeyFocus.Elsewhere));
        Assert.False(Shortcuts.Wants(EditKey.Delete, KeyFocus.Elsewhere));
        Assert.False(Shortcuts.Wants(EditKey.Paste, KeyFocus.Elsewhere));
        Assert.True(Shortcuts.Wants(EditKey.Undo, KeyFocus.Elsewhere));
        Assert.True(Shortcuts.Wants(EditKey.New, KeyFocus.Elsewhere));
    }

    [Fact]
    public void A_clip_keeps_every_setting_and_plain_text_is_not_a_clip()
    {
        var step = Make.Step("if", ("left", "%user%"), ("op", "equals"), ("right", "sam"));
        step.Then = new() { Log("yes") };
        step.Else = new() { Log("no") };
        step.Enabled = false;
        var text = Clip.Write("step", new object[] { step });
        var back = Assert.Single(Clip.Read(text)!.As<Step>());
        Assert.Equal("sam", back.Arg("right"));
        Assert.False(back.Enabled);
        Assert.Equal("yes", back.Then![0].Arg("message"));
        Assert.Equal("no", back.Else![0].Arg("message"));

        Assert.Null(Clip.Read("just some text"));
        Assert.Null(Clip.Read("{ \"cuetra\": \"cuetra.clip\", broken"));
        Assert.Null(Clip.Read("{ \"other\": 1 }"));
    }

    [Fact]
    public async Task A_copied_step_pastes_into_another_recipe_with_its_settings_and_undo_redo_work()
    {
        var (session, _, ui, d) = await PresentationTests.Open();
        using (d) await using (session)
        {
            var page = Page(session, ui, NewRecipe("alpha", Log("first"), Make.Step("wait", ("ms", "250"))), NewRecipe("beta", Log("only")));
            page.Selected = page.Items.Single(r => r.Id == "alpha");
            var wait = page.Steps.Single(s => s.Kind == "wait");
            Assert.True(Run(page, "steps", EditKey.Copy, ui, wait));
            Assert.Equal("step", Clip.Read(ui.Clipboard)!.Kind);

            page.Selected = page.Items.Single(r => r.Id == "beta");
            Assert.True(Run(page, "steps", EditKey.Paste, ui, page.Steps.Single()));
            var beta = session.Host.Runtime.Find("beta")!;
            Assert.Equal(new[] { "log", "wait" }, beta.Steps.Select(s => s.Kind));
            Assert.Equal("250", beta.Steps[1].Arg("amount"));
            Assert.Equal("milliseconds", beta.Steps[1].Arg("unit"));
            Assert.Contains("Pasted 1 step", page.LastResult);

            Assert.True(Run(page, "steps", EditKey.Undo, ui));
            Assert.Single(session.Host.Runtime.Find("beta")!.Steps);
            Assert.Contains("Undid paste 1 step", page.LastResult);
            Assert.True(Run(page, "steps", EditKey.Redo, ui));
            Assert.Equal(2, session.Host.Runtime.Find("beta")!.Steps.Count);
            Assert.Equal(2, session.Host.Runtime.Find("alpha")!.Steps.Count);
        }
    }

    [Fact]
    public async Task Several_steps_picked_with_Shift_copy_in_list_order_and_a_block_brings_its_own_steps_once()
    {
        var (session, _, ui, d) = await PresentationTests.Open();
        using (d) await using (session)
        {
            var block = Make.Step("if", ("left", "%x%"), ("op", "isEmpty"));
            block.Then = new() { Log("inside") };
            var page = Page(session, ui, NewRecipe("alpha", Log("one"), block, Log("three")), NewRecipe("beta"));
            page.Selected = page.Items.Single(r => r.Id == "alpha");
            var one = page.Steps.Single(s => s.Step?.Arg("message") == "one");
            var ifRow = page.Steps.Single(s => s.Kind == "if");
            var inside = page.Steps.Single(s => s.Step?.Arg("message") == "inside");
            var three = page.Steps.Single(s => s.Step?.Arg("message") == "three");

            // Picked bottom up, the way Shift-click after a click lower down hands them over, with the step inside the block too.
            Assert.True(Run(page, "steps", EditKey.Copy, ui, three, inside, ifRow, one));
            var clip = Clip.Read(ui.Clipboard)!;
            Assert.Equal(new[] { "log", "if", "log" }, clip.As<Step>().Select(s => s.Kind));
            Assert.Equal("one", clip.As<Step>()[0].Arg("message"));
            Assert.Single(clip.As<Step>()[1].Then!);
            Assert.Contains("Copied 3 steps", page.LastResult);

            page.Selected = page.Items.Single(r => r.Id == "beta");
            Assert.True(Run(page, "steps", EditKey.Paste, ui));
            Assert.Equal(new[] { "log", "if", "log" }, session.Host.Runtime.Find("beta")!.Steps.Select(s => s.Kind));

            // Right-clicking the selection offers them all at once, and turning them off turns off all three.
            page.Selected = page.Items.Single(r => r.Id == "alpha");
            var rows = new object[] { page.Steps[^1], page.Steps[0], page.Steps.Single(s => s.Kind == "if") };
            var menu = page.MenuForMany(rows)!;
            Assert.Contains(menu, m => m.Header == "Copy");
            menu.Click("3 steps on");
            Assert.All(session.Host.Runtime.Find("alpha")!.Steps, s => Assert.False(s.Enabled));
        }
    }

    [Fact]
    public async Task Cut_takes_the_step_out_and_paste_puts_it_after_the_selected_one()
    {
        var (session, _, ui, d) = await PresentationTests.Open();
        using (d) await using (session)
        {
            var page = Page(session, ui, NewRecipe("alpha", Log("one"), Log("two"), Log("three")));
            page.Selected = page.Items.Single(r => r.Id == "a" || r.Id == "alpha");
            Assert.True(Run(page, "steps", EditKey.Cut, ui, page.Steps[2]));
            Assert.Equal(new[] { "one", "two" }, session.Host.Runtime.Find("alpha")!.Steps.Select(s => s.Arg("message")));
            Assert.True(Run(page, "steps", EditKey.Paste, ui, page.Steps[0]));
            Assert.Equal(new[] { "one", "three", "two" }, session.Host.Runtime.Find("alpha")!.Steps.Select(s => s.Arg("message")));

            // Duplicate puts the copy right after; Delete takes it out; Undo brings it back.
            Assert.True(Run(page, "steps", EditKey.Duplicate, ui, page.Steps[0]));
            Assert.Equal(new[] { "one", "one", "three", "two" }, session.Host.Runtime.Find("alpha")!.Steps.Select(s => s.Arg("message")));
            Assert.True(Run(page, "steps", EditKey.Delete, ui, page.Steps[3]));
            Assert.Equal(3, session.Host.Runtime.Find("alpha")!.Steps.Count);
            Assert.True(Run(page, "steps", EditKey.Undo, ui));
            Assert.Equal("two", session.Host.Runtime.Find("alpha")!.Steps[3].Arg("message"));
        }
    }

    [Fact]
    public async Task Steps_paste_into_a_True_result_and_a_pasted_trigger_keeps_its_command()
    {
        var (session, _, ui, d) = await PresentationTests.Open();
        using (d) await using (session)
        {
            var check = Make.Step("if", ("left", "%user%"), ("op", "equals"), ("right", "sam"));
            var page = Page(session, ui, NewRecipe("alpha", check, Log("after")), NewRecipe("beta", Log("b")));
            page.Selected = page.Items.Single(r => r.Id == "alpha");
            Run(page, "steps", EditKey.Copy, ui, page.Steps.Single(s => s.Kind == "log"));
            var then = page.Steps.Single(s => s.IsBranch && s.Branch == "then");
            Assert.True(Run(page, "steps", EditKey.Paste, ui, then));
            Assert.Equal("after", session.Host.Runtime.Find("alpha")!.Steps[0].Then![0].Arg("message"));

            Run(page, "triggers", EditKey.Copy, ui, page.Triggers.Single());
            page.Selected = page.Items.Single(r => r.Id == "beta");
            Assert.True(Run(page, "triggers", EditKey.Paste, ui));
            Assert.Equal("!alpha", session.Host.Runtime.Find("beta")!.Triggers.Last().Command);
        }
    }

    [Fact]
    public async Task Pasting_a_recipe_into_another_Cuetra_makes_a_turned_off_copy_in_the_category_you_paste_on()
    {
        var (one, _, ui, d1) = await PresentationTests.Open();
        var (two, _, ui2, d2) = await PresentationTests.Open();
        using (d1) using (d2) await using (one) await using (two)
        {
            var source = NewRecipe("shout", Log("hi"));
            source.Enabled = true;
            var first = Page(one, ui, source);
            Run(first, "recipes", EditKey.Copy, ui, first.Items.Single(r => r.Id == "shout"));

            var existing = NewRecipe("other", Log("o"));
            existing.Group = "Alerts";
            var second = Page(two, ui2, existing);
            ui2.Clipboard = ui.Clipboard; // the Windows clipboard, shared by both windows
            Assert.True(Run(second, "recipes", EditKey.Paste, ui2, second.Items.Single(r => r.Id == "other")));
            var pasted = two.Host.Runtime.Recipes.Single(r => r.Name == "shout");
            Assert.False(pasted.Enabled);
            Assert.Equal("Alerts", pasted.Group);
            Assert.Equal("hi", pasted.Steps[0].Arg("message"));
            Assert.Contains("start turned off", second.LastResult);

            // Pasting again in the same place gives a name of its own.
            Run(second, "recipes", EditKey.Paste, ui2, second.Items.Single(r => r.Id == "other"));
            Assert.Contains(two.Host.Runtime.Recipes, r => r.Name == "shout (copy)");
        }
    }

    [Fact]
    public async Task A_category_copies_with_its_recipes_and_deleting_a_recipe_undoes()
    {
        var (session, _, ui, d) = await PresentationTests.Open();
        using (d) await using (session)
        {
            var a = NewRecipe("a", Log("a"));
            a.Group = "Zed";
            a.Folder = "Subs";
            var page = Page(session, ui, a);
            var header = page.Rows.OfType<RecipeGroupRow>().Single(h => h.Key == "Zed");
            Assert.True(Run(page, "recipes", EditKey.Duplicate, ui, header));
            var copy = session.Host.Runtime.Recipes.Single(r => r.Group == "Zed (copy)");
            Assert.Equal("Subs", copy.Folder);
            Assert.Contains(page.Rows.OfType<RecipeGroupRow>(), h => h.Key == "Zed (copy)");

            // A folder copies into the category it is pasted on.
            var folder = page.Rows.OfType<RecipeFolderRow>().First(f => f.Group == "Zed");
            Run(page, "recipes", EditKey.Copy, ui, folder);
            Run(page, "recipes", EditKey.Paste, ui, page.Rows.OfType<RecipeGroupRow>().Single(h => h.Key == "Zed (copy)"));
            Assert.Contains(session.Host.Runtime.Recipes, r => r.Group == "Zed (copy)" && r.Folder == "Subs (copy)");

            var count = session.Host.Runtime.Recipes.Count;
            ui.Answers.Enqueue(dlg => dlg.Ok.Execute(null));
            Assert.True(Run(page, "recipes", EditKey.Delete, ui, page.Items.Single(r => r.Id == "a")));
            Assert.Equal(count - 1, session.Host.Runtime.Recipes.Count);
            Run(page, "recipes", EditKey.Undo, ui);
            Assert.Equal(count, session.Host.Runtime.Recipes.Count);
            Assert.Equal("a", session.Host.Runtime.Find("a")!.Steps[0].Arg("message"));

            // Cancelling the question deletes nothing and keeps nothing to undo.
            Assert.True(Run(page, "recipes", EditKey.Delete, ui, page.Items.Single(r => r.Id == "a")));
            Assert.Equal(count, session.Host.Runtime.Recipes.Count);
        }
    }

    [Fact]
    public async Task Undo_takes_back_a_change_made_some_other_way_first()
    {
        var (session, _, ui, d) = await PresentationTests.Open();
        using (d) await using (session)
        {
            var page = Page(session, ui, NewRecipe("a", Log("one")));
            page.Selected = page.Items.Single(r => r.Id == "a" || r.Id == "alpha");
            Run(page, "steps", EditKey.Duplicate, ui, page.Steps[0]);
            // An editor window saves the recipe without going through the history.
            var r = session.Host.Runtime.Find("a")!;
            r.Name = "Renamed";
            session.Host.Store.Save(r);
            session.Host.ReloadRecipes();

            Assert.Equal(EditHistory.Elsewhere, page.History.UndoWhat);
            Run(page, "recipes", EditKey.Undo, ui);
            Assert.Equal("a", session.Host.Runtime.Find("a")!.Name);
            Assert.Equal(2, session.Host.Runtime.Find("a")!.Steps.Count);
            Run(page, "recipes", EditKey.Undo, ui);
            Assert.Single(session.Host.Runtime.Find("a")!.Steps);
            Assert.False(page.History.CanUndo);
            Assert.Equal("Nothing to undo.", page.History.Undo());
        }
    }

    [Fact]
    public async Task Paste_says_why_when_the_clipboard_has_no_copied_step()
    {
        var (session, _, ui, d) = await PresentationTests.Open();
        using (d) await using (session)
        {
            var page = Page(session, ui, NewRecipe("a", Log("one")));
            page.Selected = page.Items.Single(r => r.Id == "a" || r.Id == "alpha");
            ui.Clipboard = "hello";
            Assert.True(Run(page, "steps", EditKey.Paste, ui, page.Steps[0]));
            Assert.Contains("no copied step", page.LastResult);
            ui.Clipboard = Clip.Write("recipe", new object[] { NewRecipe("x") });
            Run(page, "steps", EditKey.Paste, ui, page.Steps[0]);
            Assert.Contains("copied recipe", page.LastResult);
            Assert.Single(session.Host.Runtime.Find("a")!.Steps);
        }
    }

    [Fact]
    public async Task Menus_show_each_edit_with_its_shortcut()
    {
        var (session, _, ui, d) = await PresentationTests.Open();
        using (d) await using (session)
        {
            var page = Page(session, ui, NewRecipe("a", Log("one")));
            page.Selected = page.Items.Single(r => r.Id == "a" || r.Id == "alpha");
            var menu = page.Steps[0].BuildMenu();
            Assert.Equal("Ctrl+C", menu.Find("Copy")!.Shortcut);
            Assert.Equal("Del", menu.Find("Delete")!.Shortcut);
            Assert.False(menu.Find("Paste")!.Command!.CanExecute(null));
            menu.Click("Copy");
            Assert.True(page.Steps[0].BuildMenu().Find("Paste")!.Command!.CanExecute(null));
            Assert.Equal("F2", page.Items.Single(r => r.Id == "a").BuildMenu().Find("Rename...")!.Shortcut);
            Assert.Contains(page.StepListMenu(), m => m.Header.StartsWith("Undo") && m.Shortcut == "Ctrl+Z");
        }
    }

    [Fact]
    public void A_folder_snapshot_puts_files_back_and_removes_new_ones()
    {
        using var d = new TempUserData();
        var dir = Path.Combine(d.Paths.Root, "snap");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "a.json"), "{ \"a\": 1 }");
        var before = FolderSnapshot.Take(dir);
        File.WriteAllText(Path.Combine(dir, "a.json"), "{ \"a\": 2 }");
        File.WriteAllText(Path.Combine(dir, "b.json"), "{}");
        Assert.False(before.SameAs(FolderSnapshot.Take(dir)));
        Assert.Equal(new[] { "a.json", "b.json" }, before.Restore().OrderBy(x => x));
        Assert.Equal("{ \"a\": 1 }", File.ReadAllText(Path.Combine(dir, "a.json")));
        Assert.False(File.Exists(Path.Combine(dir, "b.json")));
        Assert.True(before.SameAs(FolderSnapshot.Take(dir)));
    }

    [Fact]
    public void Copy_names_count_up()
    {
        var taken = new HashSet<string> { "Alerts", "Alerts (copy)" };
        Assert.Equal("New", Edits.CopyName("New", taken.Contains));
        Assert.Equal("Alerts (copy 2)", Edits.CopyName("Alerts", taken.Contains));
        Assert.Equal("Alerts (copy 2)", Edits.CopyName("Alerts (copy)", taken.Contains));
    }

    [Fact]
    public async Task Timers_queues_and_commands_copy_paste_and_undo()
    {
        var (session, shell, ui, d) = await PresentationTests.Open();
        using (d) await using (session)
        {
            session.Host.Timers.Upsert(new Cuetra.Core.Timers.TimerDefinition { Name = "Break", DurationSeconds = 90 });
            var timers = shell.Timers;
            var row = timers.Items.Single(t => t.Name == "Break");
            Assert.True(Edits.Run(timers.EditsFor("timers")!, EditKey.Duplicate, new object[] { row }, ui));
            var copy = session.Host.Timers.All().Single(t => t.Name == "Break (copy)");
            Assert.Equal(90, session.Host.Timers.Definition(copy.Id)!.DurationSeconds);
            Edits.Run(timers.EditsFor("")!, EditKey.Undo, Array.Empty<object>(), ui);
            Assert.DoesNotContain(session.Host.Timers.All(), t => t.Name == "Break (copy)");

            var queues = new QueuesViewModel(session, ui);
            session.Host.Store.SaveQueues(new[] { new QueueDefinition { Name = "alerts", Blocking = true } });
            session.Host.ReloadRecipes();
            var q = queues.Items.Single(x => x.Name == "alerts");
            Edits.Run(queues.EditsFor("queues")!, EditKey.Duplicate, new object[] { q }, ui);
            Assert.Contains(session.Host.Runtime.QueueDefinitions, x => x.Name == "alerts-copy" && x.Blocking);
            Assert.True(Edits.Run(queues.EditsFor("queues")!, EditKey.Delete, new object[] { queues.Items.Single(x => x.Name == "alerts-copy") }, ui));
            Assert.DoesNotContain(session.Host.Runtime.QueueDefinitions, x => x.Name == "alerts-copy");
            Edits.Run(queues.EditsFor("")!, EditKey.Undo, Array.Empty<object>(), ui);
            Assert.Contains(session.Host.Runtime.QueueDefinitions, x => x.Name == "alerts-copy");

            session.Host.Store.Save(NewRecipe("hug", Log("hug")));
            session.Host.ReloadRecipes();
            var commands = (CommandsViewModel)shell.Find("Commands").Page;
            var hug = commands.Items.Single(c => c.Command == "!hug");
            Edits.Run(commands.EditsFor("commands")!, EditKey.Copy, new object[] { hug }, ui);
            Edits.Run(commands.EditsFor("commands")!, EditKey.Paste, new object[] { hug }, ui);
            Assert.Equal(2, session.Host.Runtime.Find("hug")!.Triggers.Count);
            Edits.Run(commands.EditsFor("commands")!, EditKey.Undo, Array.Empty<object>(), ui);
            Assert.Single(session.Host.Runtime.Find("hug")!.Triggers);
        }
    }

    [Fact]
    public async Task Voices_and_sounds_copy_paste_delete_and_undo()
    {
        var (session, shell, ui, d) = await PresentationTests.Open();
        using (d) await using (session)
        {
            var host = session.Host;
            host.Voices.Save(new Cuetra.Core.Voice.VoiceAlias { Name = "Robo", EngineVoice = "Microsoft David Desktop", Speed = 3 });
            var voices = new VoicesPage(host, ui);
            await PresentationTests.Until(() => voices.Rows.Any(r => r.Name == "Robo"));
            var robo = voices.Rows.Single(r => r.Name == "Robo");
            Edits.Run(voices.EditsFor("voices")!, EditKey.Copy, new object[] { robo }, ui);
            Assert.True(Edits.Run(voices.EditsFor("voices")!, EditKey.Paste, new object[] { robo }, ui));
            var copy = host.Voices.All.Single(v => v.Name == "Robo (copy)");
            Assert.Equal(3, copy.Speed);
            Assert.NotEqual(robo.Voice.Id, copy.Id);
            Edits.Run(voices.EditsFor("")!, EditKey.Undo, Array.Empty<object>(), ui);
            Assert.DoesNotContain(host.Voices.All, v => v.Name == "Robo (copy)");

            host.Voices.SaveSound(new Cuetra.Core.Voice.VoiceSound { Name = "boom", Volume = 40 });
            var sounds = new VoiceSoundsPage(host, ui);
            await PresentationTests.Until(() => sounds.Rows.Any(r => r.Name == "boom"));
            var boom = sounds.Rows.Single(r => r.Name == "boom");
            ui.Answers.Enqueue(dlg => dlg.Ok.Execute(null));
            Assert.True(Edits.Run(sounds.EditsFor("sounds")!, EditKey.Delete, new object[] { boom }, ui));
            Assert.DoesNotContain(host.Voices.Sounds, x => x.Name == "boom");
            Edits.Run(sounds.EditsFor("")!, EditKey.Undo, Array.Empty<object>(), ui);
            Assert.Equal(40, host.Voices.Sounds.Single(x => x.Name == "boom").Volume);
            Edits.Run(sounds.EditsFor("")!, EditKey.Redo, Array.Empty<object>(), ui);
            Assert.DoesNotContain(host.Voices.Sounds, x => x.Name == "boom");

            // A sound named like a voice would make [Robo] mean two things, so the copy's name skips it.
            Assert.Equal("Robo (copy)", Edits.CopyName("Robo", n => host.Voices.All.Any(v => v.Name == n)));
        }
    }

    [Fact]
    public async Task Rewards_paste_as_new_rewards_and_undo_brings_a_deleted_one_back()
    {
        var (session, shell, ui, d) = await PresentationTests.Open();
        using (d) await using (session)
        {
            var host = session.Host;
            host.Rewards.Save(new Cuetra.Core.Rewards.Reward { Name = "Hydrate", TwitchCost = 100, CooldownSeconds = 30, Group = "Fun" });
            var page = shell.Rewards;
            await PresentationTests.Until(() => page.Rewards.Any(r => r.Name == "Hydrate"));
            var row = page.Rewards.Single(r => r.Name == "Hydrate");
            Assert.Contains(row.BuildMenu(), m => m.Header == "Duplicate" && m.Shortcut == "Ctrl+D");

            Edits.Run(page.EditsFor("rewards")!, EditKey.Duplicate, new object[] { row }, ui);
            var copy = host.Rewards.Rewards.Single(r => r.Name == "Hydrate (copy)");
            Assert.NotEqual(row.Reward.Id, copy.Id);
            Assert.Null(copy.TwitchId);
            Assert.Equal(("Fun", 30), (copy.Group, copy.CooldownSeconds));

            ui.Answers.Enqueue(dlg => dlg.Ok.Execute(null));
            await PresentationTests.Until(() => page.Rewards.Any(r => r.Name == "Hydrate (copy)"));
            Edits.Run(page.EditsFor("rewards")!, EditKey.Delete, new object[] { page.Rewards.Single(r => r.Name == "Hydrate") }, ui);
            await PresentationTests.Until(() => host.Rewards.Find("Hydrate") is null);
            Edits.Run(page.EditsFor("")!, EditKey.Undo, Array.Empty<object>(), ui);
            await PresentationTests.Until(() => host.Rewards.Find("Hydrate") is not null);
            Assert.Equal(row.Reward.Id, host.Rewards.Find("Hydrate")!.Id);
        }
    }

    [Fact]
    public async Task Quick_action_buttons_copy_paste_and_undo()
    {
        var (session, shell, ui, d) = await PresentationTests.Open();
        using (d) await using (session)
        {
            var host = session.Host;
            var r = NewRecipe("wave", Log("wave"));
            r.Triggers.Add(new Trigger { Kind = TriggerKind.Event, Source = QuickActions.Source, Type = QuickActions.Global, Name = "Wave", Color = "#3FA36B" });
            host.Store.Save(r);
            host.ReloadRecipes();
            var page = (ChatSettingsViewModel)shell.Find("Chat settings").Page;
            var place = page.QuickPlaces.Single(p => p.Where == QuickActions.Global);
            await PresentationTests.Until(() => place.Buttons.Any(b => b.Label == "Wave"));
            var wave = place.Buttons.Single(b => b.Label == "Wave");
            Assert.Contains(wave.BuildMenu(), m => m.Header == "Copy" && m.Shortcut == "Ctrl+C");

            Edits.Run(page.EditsFor("quickactions")!, EditKey.Copy, new object[] { wave }, ui);
            Edits.Run(page.EditsFor("quickactions")!, EditKey.Paste, new object[] { wave }, ui);
            var pasted = host.Runtime.Find("wave")!.Triggers.Where(t => t.Type == QuickActions.Global).ToList();
            Assert.Equal(new[] { "Wave", "Wave (copy)" }, pasted.Select(t => t.Name));
            Assert.Equal("#3FA36B", pasted[1].Color);

            Edits.Run(page.EditsFor("")!, EditKey.Undo, Array.Empty<object>(), ui);
            Assert.Single(host.Runtime.Find("wave")!.Triggers, t => t.Type == QuickActions.Global);

            Edits.Run(page.EditsFor("quickactions")!, EditKey.Delete, new object[] { place.Buttons.Single(b => b.Label == "Wave") }, ui);
            Assert.DoesNotContain(host.Runtime.Find("wave")!.Triggers, t => t.Type == QuickActions.Global);
            Edits.Run(page.EditsFor("")!, EditKey.Undo, Array.Empty<object>(), ui);
            Assert.Single(host.Runtime.Find("wave")!.Triggers, t => t.Type == QuickActions.Global);
        }
    }

    [Fact]
    public void Settings_lists_every_edit_shortcut()
    {
        foreach (var key in Enum.GetValues<EditKey>().Where(k => k != EditKey.Redo))
            Assert.Contains(Shortcuts.All, line => line.Keys == Shortcuts.Keys(key));
        Assert.Contains(Shortcuts.All, line => line.Keys.Contains("Ctrl+Shift+Z"));
        Assert.DoesNotContain(Shortcuts.All.Select(l => l.What).Append(Shortcuts.Help), t => t.Contains('\u2014') || t.Contains('\u2013'));
    }
}
