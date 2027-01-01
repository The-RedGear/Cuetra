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
    public async Task A_shared_command_can_be_edited_in_the_window_that_shares_it()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            session.Host.Store.Save(new Recipe { Id = "sound", Name = "Hug sound", Steps = { new Step { Kind = "log", Args = { ["message"] = "hug sound" } } } });
            session.Host.ReloadRecipes();
            await PresentationTests.Until(() => shell.Recipes.Items.Any(r => r.Id == "sound"));
            shell.Recipes.Selected = shell.Recipes.Items.Single(r => r.Id == "sound");

            var editor = shell.Recipes.TriggerEditorFor(Catalog.Triggers.First(t => t.Kind == TriggerKind.Command));
            editor.PickedCommand = editor.CommandChoices.Single(c => c.Label == "!coins");
            var shared = editor.SharedEditor!;
            Assert.True(shared.Nested && shared.MakesCommand && !shared.ShowsCommandPicker && !shared.HasVariables);
            Assert.Equal("!coins", shared.Command);
            Assert.Contains("every recipe that shares it", editor.SharedNote);
            shared.Aliases = "!money";
            shared.Rules.AddRule(shared.Rules.Available.Single(o => o.Id == "live"));

            editor.Ok.Execute(null);
            Assert.Null(editor.Error);
            var owner = session.Host.Store.LoadAll().Recipes.Single(r => r.Triggers.Any(t => t.Command == "!coins" && !t.SharesCommand));
            var command = owner.Triggers.First(t => t.Command == "!coins");
            Assert.Equal(new[] { "!money" }, command.Aliases);
            Assert.True(command.OnlyLive);
            Assert.Equal(editor.Result!.UsesCommand, command.Options!.Id);             // still the same command

            // Nothing changed: the recipe that made it is left alone.
            var second = shell.Recipes.TriggerEditorFor(Catalog.Triggers.First(t => t.Kind == TriggerKind.Command));
            second.PickedCommand = second.CommandChoices.Single(c => c.Label == "!coins");
            Assert.NotNull(second.SharedEditor);
            second.SharedEditor!.Command = "";
            second.Ok.Execute(null);
            Assert.Contains("Type the command", second.Error);                        // a broken edit is caught here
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

    [Fact]
    public void Scenes_and_groups_are_picked_from_lists_and_viewers_are_added_with_Enter()
    {
        var info = Catalog.AllTriggers.First(t => t.Id == "raid");
        TriggerEditorDialog Open(Trigger t) => new(t, info, new EditorChoices([], [], [], Groups: ["Regulars", "Artists"]), isNew: false)
        {
            Names = l => l == NameList.Scene ? ["Game", "BRB", "Starting Soon"] : [],
        };
        var d = Open(info.Create());
        RuleOption Option(string id) => d.Rules.Available.Single(o => o.Id == id);

        var scene = (NamesRule)d.Rules.AddRule(Option("scene"));
        Assert.False(scene.CanType);                                              // never typed: picked from OBS's scenes
        Assert.Equal(new[] { "Game", "BRB", "Starting Soon" }, scene.Choices);
        scene.AddName = "BRB";
        Assert.Equal(new[] { "Game", "Starting Soon" }, scene.Choices);           // a picked one leaves the list
        Assert.Equal("BRB", Assert.Single(scene.Picked).Name);

        var groups = (NamesRule)d.Rules.AddRule(Option("in-groups"));
        Assert.Equal(new[] { "Regulars", "Artists" }, groups.Choices);
        groups.AddName = "Artists";

        var viewers = (NamesRule)d.Rules.AddRule(Option("skip-viewers"));
        Assert.True(viewers.CanType);
        viewers.Typed = "@Ava, Bo";
        viewers.AddTyped.Execute(null);
        Assert.Equal(new[] { "@Ava", "Bo" }, viewers.Picked.Select(p => p.Name));
        Assert.Equal("", viewers.Typed);
        viewers.Picked[1].Remove.Execute(null);
        viewers.Typed = "Cy";                                                     // typed but not added with Enter still counts
        Assert.Contains("while OBS is on BRB", d.Rules.Sentence);
        Assert.Contains("not from @Ava or Cy", d.Rules.Sentence);

        d.Ok.Execute(null);
        Assert.Null(d.Error);
        var t = d.Result!;
        Assert.Equal(new[] { "BRB" }, t.Scenes);
        Assert.Equal(new[] { "Artists" }, t.InGroups);
        Assert.Equal(new[] { "@Ava", "Cy" }, t.SkipViewers);

        // Reopened, the saved scene is a chip and the list still comes from OBS.
        var again = Open(t);
        var back = (NamesRule)again.Rules.Rows.Single(r => r.Option.Id == "scene");
        Assert.Equal("BRB", Assert.Single(back.Picked).Name);
        Assert.Equal(new[] { "Game", "Starting Soon" }, back.Choices);

        // With OBS not connected there is nothing to pick, and the rule says how to get the list.
        var none = new TriggerEditorDialog(info.Create(), info, new EditorChoices([], [], []), isNew: true) { Names = _ => [] };
        var empty = (NamesRule)none.Rules.AddRule(none.Rules.Available.Single(o => o.Id == "scene"));
        Assert.True(empty.ShowNoChoices);
        Assert.Contains("Connect OBS", empty.NoChoices);
        none.Ok.Execute(null);
        Assert.Contains("pick a scene", none.Error);
    }

    [Fact]
    public async Task The_trigger_window_offers_the_show_rules_and_saves_and_reopens_them()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            TriggerEditorDialog Open(string id) => shell.Recipes.TriggerEditorFor(Catalog.AllTriggers.First(t => t.Id == id));
            var raid = Open("raid");
            var r = raid.Rules;
            RuleOption Option(string id) => r.Available.Single(o => o.Id == id);
            Assert.Contains(r.AvailableGroups, g => g.Key == "The show");

            ((NamesRule)r.AddRule(Option("only-viewers"))).Names = "ava, @Bo";
            r.AddRule(Option("followers"));
            var watch = (ChoiceNumberRule)r.AddRule(Option("watch-time"));
            watch.Choice = "this stream"; watch.Value = "20";
            r.AddRule(Option("skip-self"));
            var crowd = (ChoiceNumberRule)r.AddRule(Option("viewer-count"));
            crowd.Choice = "between"; crowd.Value = "50"; crowd.Value2 = "5";
            var v = (VariableRule)r.AddRule(Option("variable"));
            v.Name = "gameMode"; v.Compare = "is not"; v.Value = "off";
            var early = (ChoiceNumberRule)r.AddRule(Option("stream-time"));
            early.Value = "15";
            r.AddRule(Option("ads"));
            var all = (ChoiceNumberRule)r.AddRule(Option("per-stream"));
            all.Value = "2";
            var each = (ChoiceNumberRule)r.AddRule(Option("per-stream"));
            Assert.Equal(RuleList.EachViewer, each.Choice);                           // the second one is per viewer
            Assert.DoesNotContain(r.Available, o => o.Id == "per-stream");
            var dates = (DatesRule)r.AddRule(Option("dates"));
            Assert.Contains("from Dec 1 to Dec 31", r.Sentence);
            Assert.Contains("only from ava or @Bo", r.Sentence);
            Assert.Contains("with 50 to 5 viewers", r.Sentence);
            Assert.Contains("when %gameMode% is not off", r.Sentence);
            Assert.Contains("in the first 15 minutes of the stream", r.Sentence);
            Assert.Contains("at most 2 times a stream, at most once a stream for each viewer", r.Sentence);
            // Each rule has its own card, so the top of the window says the first two and how many more.
            Assert.True(r.SentenceIsLong);
            Assert.EndsWith("and 9 more rules.", r.ShownSentence);
            Assert.DoesNotContain("from Dec 1", r.ShownSentence);
            r.ToggleSentence.Execute(null);
            Assert.Equal(r.Sentence, r.ShownSentence);
            Assert.Equal("Show less", r.SentenceToggle);
            r.ToggleSentence.Execute(null);

            raid.Ok.Execute(null);
            Assert.Null(raid.Error);
            var t = raid.Result!;
            Assert.Equal(new[] { "ava", "@Bo" }, t.OnlyViewers);
            Assert.True(t.FollowersOnly && t.SkipSelf && t.SkipDuringAds);
            Assert.Equal((20d, "stream"), (t.MinWatchMinutes!.Value, t.WatchScope));
            Assert.Equal((5, 50), (t.MinViewers!.Value, t.MaxViewers!.Value));     // put in order
            Assert.Equal(("gameMode", "is not", "off"), (t.VarName, t.VarCompare, t.VarValue));
            Assert.Equal((15, "within"), (t.LiveMinutes!.Value, t.LiveMode));
            Assert.Equal((2, 1), (t.MaxPerStream!.Value, t.MaxPerViewer!.Value));
            Assert.Equal(("12-01", "12-31"), (t.FromDate, t.ToDate));

            var again = new TriggerEditorDialog(t, Catalog.AllTriggers.First(x => x.Id == "raid"), new EditorChoices([], [], []), isNew: false);
            var ids = again.Rules.Rows.Select(x => x.Option.Id).ToList();
            foreach (var id in new[] { "only-viewers", "followers", "watch-time", "skip-self", "viewer-count", "variable", "stream-time", "ads", "dates" }) Assert.Contains(id, ids);
            Assert.Equal(2, ids.Count(i => i == "per-stream"));
            again.Ok.Execute(null);
            Assert.Equal((2, 1, 5, 50), (again.Result!.MaxPerStream!.Value, again.Result.MaxPerViewer!.Value, again.Result.MinViewers!.Value, again.Result.MaxViewers!.Value));

            dates.From = "13-40";
            raid.Ok.Execute(null);
            Assert.Contains("month and day", raid.Error);
        }
    }

    [Fact]
    public async Task The_trigger_window_shows_only_the_rules_added_and_reads_them_back()
    {
        var (session, shell, _, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            TriggerEditorDialog Open(string id) => shell.Recipes.TriggerEditorFor(Catalog.AllTriggers.First(t => t.Id == id));
            RuleOption Option(RuleList r, string id) => r.Available.Single(o => o.Id == id);
            var cheer = Open("twitch:chat.cheer");
            var r = cheer.Rules;
            Assert.Equal(new[] { "bots" }, r.Rows.Select(x => x.Option.Id));          // only Skip bots, the usual
            Assert.Equal("Runs on Cheer, every time.", r.Sentence);
            Assert.Equal(new[] { "amount", "first-time", "live" }, r.Suggestions.Select(o => o.Id));
            Assert.Equal("Bits", Option(r, "amount").Title);
            Assert.DoesNotContain(r.Available, o => o.Id == "tier");                  // a cheer has no tier

            var bits = (AmountRule)r.AddRule(Option(r, "amount"));
            bits.Compare = "between"; bits.Value = "100"; bits.Value2 = "500";
            r.AddRule(Option(r, "live"));
            var days = (DaysRule)r.AddRule(Option(r, "days"));
            days.Days[4].IsOn = true; days.Days[5].IsOn = true;
            var cd = (CooldownRule)r.AddRule(Option(r, "cooldown"));
            cd.Seconds = "60";
            Assert.Equal("amount", r.Rows[0].Option.Id);                              // in the list's order, not the order added
            Assert.Equal("Runs on Cheer with 100 to 500 bits, while you are live, on Fri and Sat and at most once every minute.", r.Sentence);
            Assert.DoesNotContain(r.Suggestions, o => o.Id is "amount" or "live");

            cheer.Ok.Execute(null);
            var t = cheer.Result!;
            Assert.Equal(("bits", 100d, 500d), (t.Amount, t.AtLeast!.Value, t.AtMost!.Value));
            Assert.True(t.OnlyLive && t.IgnoreBots);
            Assert.Equal(new[] { "Friday", "Saturday" }, t.Days);
            Assert.Equal(60, t.Cooldown!.GlobalSeconds);

            // Taking a rule off undoes it.
            var again = Open("twitch:chat.cheer");
            again.Rules.Rows.Single(x => x.Option.Id == "bots").Remove.Execute(null);
            var live = again.Rules.AddRule(Option(again.Rules, "live"));
            live.Remove.Execute(null);
            again.Ok.Execute(null);
            Assert.False(again.Result!.IgnoreBots || again.Result.OnlyLive);

            // Subs get a Tier rule; a half-filled rule says what to fix.
            var resub = Open("resub");
            var tier = (TierRule)resub.Rules.AddRule(Option(resub.Rules, "tier"));
            tier.Tiers[0].IsOn = false; tier.Tiers[3].IsOn = true;
            Assert.Contains("at Prime", resub.Rules.Sentence);
            var hours = (HoursRule)resub.Rules.AddRule(Option(resub.Rules, "hours"));
            hours.From = "25:00";
            resub.Ok.Execute(null);
            Assert.Contains("24 hour clock", resub.Error);
            hours.From = "20:00";
            resub.Ok.Execute(null);
            Assert.Equal(new[] { "prime" }, resub.Result!.Tiers);

            // Opening a saved trigger shows its rules again.
            var reopened = new TriggerEditorDialog(t, Catalog.AllTriggers.First(x => x.Id == "twitch:chat.cheer"), new EditorChoices([], [], []), isNew: false);
            Assert.Equal(new[] { "amount", "bots", "live", "days", "cooldown" }, reopened.Rules.Rows.Select(x => x.Option.Id));

            Assert.False(Open("twitch:ads.ad-run").Rules.Available.Any(o => o.Tint == RuleTint.Who));
            var command = Open("command").Rules.Available.Select(o => o.Id).ToList();
            Assert.DoesNotContain("in-groups", command);                                  // Viewers and groups covers it
            Assert.Contains("matching", command); Assert.Contains("viewers", command); Assert.Contains("counts", command); Assert.Contains("cooldown", command);
            Assert.Contains(cheer.Rules.ListMenu("rules")!, e => e.Header == "Hours");
        }
    }
}
