using Cuetra.Core.Recipes;
using Cuetra.Presentation;

namespace Cuetra.Core.Tests;

/// <summary>Triggers Cuetra does not receive live yet are not offered anywhere, and come back once they work.</summary>
public class TriggerOfferTests
{
    static IEnumerable<MenuEntry> All(IEnumerable<MenuEntry> menu) => menu.SelectMany(e => All(e.Children ?? []).Prepend(e));

    [Fact]
    public async Task Triggers_that_do_not_work_live_are_not_offered_but_a_recipe_that_has_one_still_opens()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var later = Catalog.Triggers.First(t => !t.Live && t.Kind == TriggerKind.Event);
            var live = Catalog.Triggers.First(t => t.Live && t.Kind == TriggerKind.Event && t.Title != later.Title);

            var picked = new List<TriggerInfo>();
            var add = shell.Recipes.TriggerAddMenu(picked.Add);
            var lines = All(add).Where(e => e.Children is null && e.Command is not null).ToList();
            Assert.Contains(lines, e => e.Header == live.Title);
            Assert.DoesNotContain(lines, e => e.Header.Contains("simulate only"));
            foreach (var e in lines.Where(e => e.Header == later.Title)) { e.Command!.Execute(null); }
            Assert.DoesNotContain(picked, t => !t.Live);

            // Search leaves them out too.
            var search = add.SearchFor(later.Title);
            foreach (var e in search.Where(e => e.Command is not null)) e.Command!.Execute(null);
            Assert.DoesNotContain(picked, t => !t.Live);

            // An imported recipe that uses one still opens, and the editor says it does not work live yet.
            var t = later.Create();
            var editor = new TriggerEditorDialog(t, later, new EditorChoices([], [], []), isNew: false);
            Assert.Equal((later.Title, "Does not work live yet"), (editor.SelectedEvent!.Label, editor.SelectedEvent.Where));
            Assert.DoesNotContain(editor.EventChoices.Skip(1), c => Catalog.Triggers.Any(x => !x.Live && x.Type == c.Type && !Catalog.Triggers.Any(y => y.Live && y.Type == c.Type)));
        }
    }

    static TriggerInfo Find(string title, string? category = null) =>
        Catalog.Triggers.First(t => t.Live && t.Title == title && (category is null || t.Category.StartsWith(category)));

    [Fact]
    public async Task The_trigger_window_shows_only_what_customizes_the_trigger()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            // Ad Run: Twitch's logo and name in the title bar, no Event list, no platform or roles, its variables folded with what they hold.
            var ad = shell.Recipes.TriggerEditorFor(Find("Ad Run"));
            Assert.Equal("twitch", ad.Badge!.Logo);
            Assert.Equal("Twitch", ad.Subtitle);
            Assert.False(ad.ShowsEventPicker);
            Assert.False(ad.ShowsPlatform);
            Assert.False(ad.HasViewer);
            Assert.False(ad.HasFilters);                  // Only when holds just "Only while you are live"
            Assert.True(ad.HasOnlyWhen && ad.ShowsOnlyLive);
            Assert.IsType<TriggerHeader>(ad.HeaderExtra);
            Assert.NotEmpty(ad.Gives);
            Assert.All(ad.Gives, g => Assert.Matches("^%[^%]+%$", g.Token));

            // Chat message: from several platforms, so it asks which one, by name, and who can set it off.
            var chat = shell.Recipes.TriggerEditorFor(Catalog.Triggers.First(t => t.Live && t.Type == "chat.message"));
            Assert.True(chat.ShowsPlatform && chat.HasViewer && chat.HasMessageFilter && chat.HasGif);
            Assert.Equal("Any platform", chat.PlatformChoices[0]);
            Assert.Contains("Twitch", chat.PlatformChoices);
            Assert.DoesNotContain(chat.PlatformChoices, c => c == c.ToLowerInvariant());
            chat.PlatformChoice = "Twitch";
            Assert.Equal("twitch", chat.Source);
            Assert.True(chat.Ok.CanExecute(null));
            chat.Ok.Execute(null);
            Assert.Equal("twitch", chat.Result!.Source);

            // A command keeps Who can set it off and the platform.
            var command = shell.Recipes.TriggerEditorFor(Catalog.Triggers.First(t => t.Kind == TriggerKind.Command));
            Assert.True(command.ShowsPlatform && command.HasViewer);
            Assert.Equal("Chat command", command.Subtitle);

            // Clicking a variable copies it.
            var copied = ad.Gives[0];
            copied.Copy.Execute(null);
            Assert.Equal($"Copied {copied.Token}.", shell.Recipes.LastResult);
        }
    }

    [Fact]
    public async Task A_command_trigger_can_share_a_command_made_in_another_recipe()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            session.Host.Store.Save(new Recipe { Id = "sound", Name = "Hug sound", Steps = { new Step { Kind = "log", Args = { ["message"] = "hug sound" } } } });
            session.Host.ReloadRecipes();
            await PresentationTests.Until(() => shell.Recipes.Items.Any(r => r.Id == "sound"));
            shell.Recipes.Selected = shell.Recipes.Items.Single(r => r.Id == "sound");

            var editor = shell.Recipes.TriggerEditorFor(Catalog.Triggers.First(t => t.Kind == TriggerKind.Command));
            Assert.True(editor.ShowsCommandPicker && editor.MakesCommand);
            Assert.Equal("New command", editor.CommandChoices[0].Label);
            var coins = editor.CommandChoices.Single(c => c.Label == "!coins");
            editor.PickedCommand = coins;
            Assert.True(editor.SharesCommand);
            Assert.False(editor.HasViewer || editor.ShowsPlatform);     // its settings live with the command
            Assert.Contains("!coins", editor.SharedWords);
            Assert.Equal("Everyone", editor.SharedWho);
            editor.Ok.Execute(null);
            Assert.Null(editor.Error);
            Assert.Equal(coins.Id, editor.Result!.UsesCommand);
            Assert.Null(editor.Result.Command);

            // The command's own recipe now has that id written down, so the link survives a restart.
            var saved = session.Host.Store.LoadAll().Recipes.Single(r => r.Triggers.Any(t => t.Command == "!coins"));
            Assert.Equal(coins.Id, saved.Triggers.First(t => t.Command == "!coins").Options!.Id);

            // A new command gets its own id (it used to be "!" for every one) and a cooldown from this window.
            var fresh = shell.Recipes.TriggerEditorFor(Catalog.Triggers.First(t => t.Kind == TriggerKind.Command));
            fresh.Command = "!hug";
            fresh.UserCooldown = "10";
            fresh.Ok.Execute(null);
            Assert.NotEqual("!", fresh.Result!.Options!.Id);
            Assert.Equal(10, fresh.Result.Cooldown!.UserSeconds);
            Assert.Equal("10 s each", fresh.CooldownSummary);
        }
    }

    [Fact]
    public async Task A_step_window_shows_its_area_and_folds_what_it_gives_the_next_steps()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var send = shell.Recipes.EditorFor(new Step { Kind = "chat.send" });
            Assert.Equal("Chat", send.Subtitle);
            Assert.Equal("Chat", send.Badge!.Logo);
            Assert.Equal(new[] { "%messageId%", "%sentAs%", "%pinnedUntil%" }, send.Gives.Select(g => g.Token));
            Assert.Equal("3 variables", send.GivesSummary);
            send.Gives[0].Copy.Execute(null);
            Assert.Equal("Copied %messageId%.", shell.Recipes.LastResult);

            // Play sound lists what it sets from its own settings, and the list follows them.
            var sound = shell.Recipes.EditorFor(new Step { Kind = "sound.play" });
            Assert.True(sound.HasGives);
            Assert.All(sound.Gives, g => Assert.StartsWith("%sound", g.Token, StringComparison.OrdinalIgnoreCase));
        }
    }

    [Fact]
    public async Task Add_menus_put_favorites_and_the_most_used_at_the_top()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            static List<string> Headers(MenuEntry[] m) => m.Select(e => e.Header).ToList();
            var steps = shell.Recipes.StepAddMenu(_ => { });
            Assert.Contains("Ctrl+click a step to add it to Favorites", Headers(steps));
            var blocks = Headers(steps).IndexOf("Building blocks");
            Assert.Equal(new[] { "Group", "If", "Delay", "Set run variable", "Set global variable", "Run another recipe", "Send message" }.Length,
                RecipesViewModel.BuildingBlocks.Count);
            Assert.All(RecipesViewModel.BuildingBlocks, k => Assert.NotNull(Catalog.Step(k)));
            Assert.Equal(Catalog.Step("group")!.Title, steps[blocks + 1].Header);

            // Ctrl+click stars a step: it shows at the top with a star, and is kept for the show.
            var send = steps.Skip(blocks).First(e => e.Header == Catalog.Step("chat.send")!.Title);
            send.Star!();
            Assert.StartsWith("Added", shell.Recipes.LastResult);
            steps = shell.Recipes.StepAddMenu(_ => { });
            Assert.Equal("Favorites", steps[2].Header);
            Assert.Equal(send.Header, steps[3].Header);
            Assert.True(steps[3].IsStarred);
            Assert.Contains("chat.send", File.ReadAllText(Path.Combine(d.Paths.Root, "favorite-steps.json")));
            steps[3].Star!();
            Assert.Contains("Ctrl+click a step to add it to Favorites", Headers(shell.Recipes.StepAddMenu(_ => { })));

            // The trigger menu: the most used triggers that Cuetra receives live, all of them real.
            Assert.All(RecipesViewModel.CommonTriggers, id => Assert.Contains(Catalog.AllTriggers, t => t.Id == id && t.Live));
            var picked = new List<TriggerInfo>();
            var triggers = shell.Recipes.TriggerAddMenu(picked.Add);
            var most = Headers(triggers).IndexOf("Most used");
            Assert.Equal("Command", triggers[most + 1].Header);
            triggers[most + 1].Command!.Execute(null);
            Assert.Equal("command", Assert.Single(picked).Id);
        }
    }

    [Fact]
    public async Task Send_message_keeps_its_switches_in_one_card_with_Pin_for_below_it()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var rows = shell.Recipes.EditorFor(new Step { Kind = "chat.send" }).Rows;
            var card = Assert.Single(rows.OfType<FieldChipRow>());
            Assert.Equal(new[] { "bot", "fallback", "pin", "pinUntilEnd", "reply", "optional" }, card.Fields.Select(f => f.Spec.Name));
            var after = rows[rows.ToList().IndexOf(card) + 1];
            Assert.Contains(((FieldRow)after).Fields, f => f.Spec.Name == "pinFor");
            Assert.False(((FieldRow)after).IsShown);   // only while Pin it is on
            card.Fields.Single(f => f.Spec.Name == "pin").BoolValue = true;
            Assert.True(((FieldRow)after).IsShown);
        }
    }

    [Fact]
    public async Task A_trigger_window_offers_only_while_live_and_a_cooldown()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            TriggerEditorDialog Open(string id) => shell.Recipes.TriggerEditorFor(Catalog.AllTriggers.First(t => t.Id == id));
            var follow = Open("twitch:channel.follow");
            Assert.True(follow.ShowsOnlyLive && follow.ShowsTriggerCooldown && follow.HasOnlyWhen);
            follow.OnlyLive = true;
            follow.GlobalCooldown = "30";
            follow.Ok.Execute(null);
            Assert.True(follow.Result!.OnlyLive);
            Assert.Equal(30, follow.Result.Cooldown!.GlobalSeconds);

            var bad = Open("twitch:channel.follow");
            bad.GlobalCooldown = "soon";
            bad.Ok.Execute(null);
            Assert.Contains("whole number of seconds", bad.Error);

            Assert.False(Open("twitch:channel.stream-online").ShowsOnlyLive);   // going live is never "while live"
            var command = Open("command");
            Assert.False(command.ShowsTriggerCooldown);                          // commands keep theirs under Cooldown and counting
            Assert.True(command.ShowsOnlyLive);
        }
    }
}
