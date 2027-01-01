using Cuetra.Core.Recipes;
using Cuetra.Presentation;
using static Cuetra.Core.Tests.PresentationTests;

namespace Cuetra.Core.Tests;

public class StepEditingTests
{
    static RecipesViewModel Pick(ShellViewModel shell, string id)
    {
        var page = shell.Recipes;
        page.Selected = page.Items.Single(r => r.Id == id);
        return page;
    }

    [Fact]
    public async Task Search_to_add_closes_when_you_click_away_even_with_text_still_in_the_box()
    {
        var (session, shell, _, d) = await Open();
        await using (session) using (d)
        {
            var page = Pick(shell, "hello");

            page.StepSearch = "send";
            Assert.True(page.HasStepMatches);
            page.DismissStepSearch.Execute(null);
            Assert.False(page.HasStepMatches);
            Assert.Equal("send", page.StepSearch);
            Assert.Equal("chat.send", page.StepMatches.First().Kind);
            page.OpenStepSearch.Execute(null);
            Assert.True(page.HasStepMatches);
            page.StepSearch = "send message";
            Assert.True(page.HasStepMatches);

            page.TriggerSearch = "raid";
            Assert.True(page.HasTriggerMatches);
            page.DismissTriggerSearch.Execute(null);
            Assert.False(page.HasTriggerMatches);
            Assert.Equal("raid", page.TriggerSearch);
            Assert.NotEmpty(page.TriggerMatches);
            page.OpenTriggerSearch.Execute(null);
            Assert.True(page.HasTriggerMatches);
            page.ClearTriggerSearch.Execute(null);
            Assert.False(page.HasTriggerMatches);
            Assert.Equal("", page.TriggerSearch);
        }
    }

    [Fact]
    public async Task Search_adds_a_step_after_filling_in_its_editor()
    {
        var (session, shell, ui, d) = await Open();
        await using (session) using (d)
        {
            var page = Pick(shell, "hello");
            page.StepSearch = "send";
            Assert.Equal("chat.send", page.StepMatches.First().Kind);

            // Leaving the required message empty is refused, then filled in.
            ui.Answers.Enqueue(dlg =>
            {
                var e = (StepEditorDialog)dlg;
                e.Ok.Execute(null);
                Assert.Contains("Fill in Message", e.Error);
                e.Fields.Single(f => f.Spec.Name == "text").Value = "Second hello, %user%";
                e.Fields.Single(f => f.Spec.Name == "reply").BoolValue = true;
                e.Weight = "0";
                e.Ok.Execute(null);
                Assert.Contains("positive", e.Error);
                e.Weight = "3";
                e.Ok.Execute(null);
            });
            page.PickStep.Execute(null);

            Assert.Equal("", page.StepSearch);
            var steps = session.Host.Runtime.Find("hello")!.Steps;
            Assert.Equal("Second hello, %user%", steps.Last().Arg("text"));
            Assert.Equal("true", steps.Last().Arg("reply"));
            Assert.Equal(3, steps.Last().Weight);
            Assert.Equal("Send message", page.Steps.Last().Title);
        }
    }

    [Fact]
    public async Task Step_menu_edits_moves_toggles_and_deletes()
    {
        var (session, shell, ui, d) = await Open();
        await using (session) using (d)
        {
            var page = Pick(shell, "hello");
            page.Steps[0].BuildMenu().Click("Add after", "Flow", "Write to Activity");   // needs no editor? it has a note, so it asks
            Assert.Single(session.Host.Runtime.Find("hello")!.Steps);                      // cancelled: nothing added

            ui.Answers.Enqueue(dlg => { ((StepEditorDialog)dlg).Fields[0].Value = "noted"; dlg.Ok.Execute(null); });
            page.Steps[0].BuildMenu().Click("Add after", "Flow", "Write to Activity");
            Assert.Equal(new[] { "chat.send", "log" }, session.Host.Runtime.Find("hello")!.Steps.Select(s => s.Kind).ToArray());

            page.Steps[1].BuildMenu().Click("Move up");
            Assert.Equal("log", session.Host.Runtime.Find("hello")!.Steps[0].Kind);

            page.Steps[0].BuildMenu().Click("Enabled");
            Assert.False(session.Host.Runtime.Find("hello")!.Steps[0].Enabled);

            ui.Answers.Enqueue(dlg => { ((StepEditorDialog)dlg).Fields[0].Value = "changed"; dlg.Ok.Execute(null); });
            page.Steps[0].EditCommand.Execute(null);
            Assert.Equal("changed", session.Host.Runtime.Find("hello")!.Steps[0].Arg("message"));

            page.Steps[0].BuildMenu().Click("Duplicate");
            Assert.Equal(3, session.Host.Runtime.Find("hello")!.Steps.Count);
            page.Steps[0].BuildMenu().Click("Delete");
            page.Steps[0].BuildMenu().Click("Delete");
            Assert.Equal("chat.send", session.Host.Runtime.Find("hello")!.Steps.Single().Kind);
        }
    }

    [Fact]
    public async Task The_add_menu_goes_area_group_step_with_search_and_recent_steps()
    {
        var (session, shell, ui, d) = await Open();
        await using (session) using (d)
        {
            var page = Pick(shell, "hello");
            var add = page.StepListMenu().Find("Add")!.Children!;

            // Areas in a set order; the small ones open straight onto steps, the big ones onto groups.
            Assert.Equal(new[] { "Chat", "Sound", "Voice", "Overlays", "PNG Tuber", "AI", "Twitch", "OBS Studio", "Stream Deck", "Lumia Stream", "VTube Studio", "Viewers", "Points and timers", "Giveaways and lists", "Flow", "On and off", "Variables", "Text and math", "Files and web", "This PC", "Code" },
                add.Where(m => m.Children is not null).Select(m => m.Header).ToArray());
            foreach (var area in add.Where(m => m.Children is not null))
                Assert.False(string.IsNullOrWhiteSpace(area.Glyph), $"{area.Header} in Add has no icon");
            Assert.Equal(new[] { "Channel", "Chat", "Moderation", "Guest Star", "Power-ups", "Raids and shoutouts", "Ads", "Polls and predictions", "Look up" },
                add.Find("Twitch")!.Children!.Select(m => m.Header).ToArray());
            Assert.NotNull(add.Find("Twitch", "Moderation", "Timeout viewer"));
            Assert.NotNull(add.Find("Points and timers", "Rewards", "Set stream mode"));
            Assert.NotNull(add.Find("Points and timers", "Rewards", "Set reward scene"));
            Assert.NotNull(add.Find("Points and timers", "Rewards", "Change reward tag"));
            Assert.Null(add.Find("Points and timers", "Rewards", "Switch reward tag"));   // tags are labels: no switch
            Assert.NotNull(add.Find("Twitch", "Guest Star", "Start Guest Star session"));
            Assert.NotNull(add.Find("Twitch", "Power-ups", "Get Custom Power-up info"));
            Assert.NotNull(add.Find("OBS Studio", "Switch scene"));
            Assert.NotNull(add.Find("Flow", "Delay"));
            Assert.Null(add.Find("Recent"));
            Assert.Null(add.Find("Kick"));   // only once Kick is turned on
            session.Platforms.Load(new[] { "twitch", "kick" }, _ => { });
            var withKick = page.StepListMenu().Find("Add")!.Children!;
            Assert.NotNull(withKick.Find("Kick", "Moderation", "Timeout viewer"));
            Assert.False(string.IsNullOrWhiteSpace(withKick.Find("Kick")!.Glyph), "Kick in Add has no icon");
            session.Platforms.Load(new[] { "twitch", "youtube" }, _ => { });
            var withYouTube = page.StepListMenu().Find("Add")!.Children!;
            Assert.False(string.IsNullOrWhiteSpace(withYouTube.Find("YouTube")!.Glyph), "YouTube in Add has no icon");

            // The search box finds a step by any word and shows the action name.
            var hits = add.SearchFor("timeout");
            Assert.StartsWith("Timeout viewer", hits[0].Header);
            Assert.DoesNotContain(" > ", hits[0].Header);
            Assert.Equal("No steps match. Try fewer words.", Assert.Single(add.SearchFor("zzz")).Header);
            Assert.False(add.SearchFor("zzz")[0].Command!.CanExecute(null));

            // Picking a search result adds the step, and it shows under Recent next time.
            ui.Answers.Enqueue(dlg => dlg.Ok.Execute(null));
            add.SearchFor("delay")[0].Command!.Execute(null);
            Assert.Equal("wait", session.Host.Runtime.Find("hello")!.Steps.Last().Kind);
            page.StepListMenu().Click("Add", "Flow", "Stop");

            var again = page.StepListMenu().Find("Add")!.Children!;
            var recent = again.SkipWhile(m => m.Header != "Recent").Skip(1).TakeWhile(m => !m.IsSeparator).Select(m => m.Header).ToArray();
            Assert.Equal(new[] { "Stop", "Delay" }, recent);
            Assert.True(File.Exists(Path.Combine(session.Host.Paths.Root, "recent-steps.json")));
        }
    }

    [Fact]
    public async Task If_steps_show_empty_branches_you_can_add_into()
    {
        var (session, shell, ui, d) = await Open();
        await using (session) using (d)
        {
            var page = Pick(shell, "hello");
            ui.Answers.Enqueue(dlg =>
            {
                var e = (StepEditorDialog)dlg;
                e.Fields.Single(f => f.Spec.Name == "left").Value = "%isMod%";
                e.Fields.Single(f => f.Spec.Name == "op").Value = "isTrue";
                e.Ok.Execute(null);
            });
            page.StepListMenu().Click("Add", "Flow", "If / else");
            var branches = page.Steps.Where(s => s.IsBranch).ToList();
            Assert.Equal(new[] { "then", "else" }, branches.Select(p => p.Branch).ToArray());
            Assert.Equal("(0)", branches[0].CountText);

            page.Steps.Single(s => s.IsBranch && s.Branch == "then").BuildMenu().Click("Add", "Flow", "Stop");
            var iff = session.Host.Runtime.Find("hello")!.Steps.Last();
            Assert.Equal("stop", iff.Then!.Single().Kind);

            // Deleting a step with steps inside asks first.
            page.Steps.Single(s => s.Kind == "if").BuildMenu().Click("Delete");
            Assert.Equal(2, session.Host.Runtime.Find("hello")!.Steps.Count);
            ui.Answers.Enqueue(dlg => dlg.Ok.Execute(null));
            page.Steps.Single(s => s.Kind == "if").BuildMenu().Click("Delete");
            Assert.Single(session.Host.Runtime.Find("hello")!.Steps);
        }
    }

    [Fact]
    public async Task The_trigger_Add_menu_has_search_recent_triggers_and_area_icons_like_the_step_menu()
    {
        var (session, shell, ui, d) = await Open();
        await using (session) using (d)
        {
            var page = Pick(shell, "hello");
            IReadOnlyList<MenuEntry> Add() => page.TriggerListMenu().Find("Add")!.Children!;

            var menu = Add();
            Assert.NotNull(menu[0].Find);                                   // a search box comes first
            Assert.Null(menu.Find("Recent"));                               // nothing added yet
            Assert.NotNull(menu.Find("Twitch")!.Glyph);
            Assert.NotNull(menu.Find("OBS Studio")!.Glyph);

            var hit = menu[0].Find!("raid send").First();
            Assert.Contains("Raid", hit.Header);
            Assert.DoesNotContain(" > ", hit.Header);
            hit.Command!.Execute(null);
            Assert.Contains(session.Host.Runtime.Find("hello")!.Triggers, t => t.Type == "raid.send");

            // Added once, it is under Recent the next time, and still there after a restart.
            Assert.NotNull(Add().Find("Recent"));
            Assert.Contains(Add(), m => m.Header.StartsWith("Raid Send") && m.Header.EndsWith("Twitch"));
            var raidSend = Catalog.Triggers.First(t => t.Type == "raid.send").Id;
            Assert.Contains(raidSend, File.ReadAllText(Path.Combine(session.Host.Paths.Root, "recent-triggers.json")));
            Assert.Empty(menu[0].Find!("zzqqxx").Where(m => m.Command?.CanExecute(null) == true));
        }
    }

    [Fact]
    public async Task The_event_list_shows_plain_names_and_where_they_come_from_not_codes()
    {
        var (session, shell, ui, d) = await Open();
        await using (session) using (d)
        {
            var page = Pick(shell, "hello");
            page.TriggerSearch = "raid";
            page.PickTrigger.Execute(page.TriggerMatches.First());
            ui.Answers.Enqueue(dlg =>
            {
                var e = (TriggerEditorDialog)dlg;
                Assert.Equal("Raid", e.SelectedEvent!.Label);
                Assert.Equal("Twitch", e.SelectedEvent.Where);
                // "OBS Recording Started" reads as "Recording Started": the area already says OBS.
                var recording = e.EventChoices.Single(c => c.Type == "recording-started");
                Assert.Equal("Recording Started", recording.Label);
                Assert.Contains("OBS Studio", recording.Where);
                Assert.Contains("Meld Studio", recording.Where);
                Assert.Equal("*", e.EventChoices.Last().Type);
                Assert.DoesNotContain(e.EventChoices, c => c.Label.Contains('.') || c.Label.Contains('-'));

                e.SelectedEvent = e.EventChoices.Single(c => c.Type == "raid.send");
                Assert.Equal("raid.send", e.Type);
                Assert.Equal("Raid Send", e.SelectedEvent!.Label);
                // Guest Star Session Begin does not work live yet, so it is not offered. Raid Cancelled does now.
                Assert.DoesNotContain(e.EventChoices, c => c.Type == "guest-star.session-begin");
                Assert.Contains(e.EventChoices, c => c.Type == "raid.cancelled");
                // A type written by hand that Cuetra does not list is kept, named by its code.
                e.Type = "my.custom-thing";
                Assert.Equal("Not in Cuetra's list", e.SelectedEvent!.Where);
                e.Cancel.Execute(null);
            });
            page.Triggers.Last().EditCommand.Execute(null);
            Assert.Empty(ui.Answers);
        }
    }

    [Fact]
    public async Task Triggers_are_added_edited_and_turned_off_in_the_app()
    {
        var (session, shell, ui, d) = await Open();
        await using (session) using (d)
        {
            var page = Pick(shell, "hello");
            page.TriggerSearch = "raid";
            page.PickTrigger.Execute(page.TriggerMatches.First());       // raid needs nothing typed in
            Assert.Contains(session.Host.Runtime.Find("hello")!.Triggers, t => t.Type == "raid");

            ui.Answers.Enqueue(dlg =>
            {
                var e = (TriggerEditorDialog)dlg;
                e.Command = "!";
                e.Ok.Execute(null);
                Assert.Contains("Type the command", e.Error);
                e.Command = "!hey";
                e.Aliases = "!yo, !sup";
                e.ModOnly = true;
                e.Ok.Execute(null);
            });
            page.Triggers.First().EditCommand.Execute(null);
            var t0 = session.Host.Runtime.Find("hello")!.Triggers[0];
            Assert.Equal("!hey", t0.Command);
            Assert.Equal(new[] { "!yo", "!sup" }, t0.Aliases!.ToArray());
            Assert.Equal(new[] { "moderator" }, t0.Roles!.ToArray());

            page.Triggers.First().BuildMenu().Click("Enabled");
            Assert.False(session.Host.Runtime.Find("hello")!.Triggers[0].Enabled);
            Assert.Equal("No", page.Triggers.First().EnabledText);

            page.Triggers.Last().BuildMenu().Click("Delete");
            Assert.DoesNotContain(session.Host.Runtime.Find("hello")!.Triggers, t => t.Type == "raid");
        }
    }

    [Fact]
    public async Task Search_to_add_shows_the_action_name_and_still_matches_the_area()
    {
        var (session, shell, _, d) = await Open();
        await using (session) using (d)
        {
            var page = Pick(shell, "hello");

            page.StepSearch = "send message";
            var send = page.StepMatches.First(h => h.Kind == "chat.send");
            Assert.Equal("Send message", send.Label);
            Assert.DoesNotContain(" > ", send.Label);
            Assert.All(page.StepMatches, h => Assert.DoesNotContain(" > ", h.Label));

            // Typing the area or kind still finds the step, even though the row does not show the path.
            page.StepSearch = "obs.scene";
            Assert.Contains(page.StepMatches, h => h.Kind == "obs.scene");
            page.StepSearch = "OBS Studio switch";
            Assert.Contains(page.StepMatches, h => h.Kind == "obs.scene" && h.Label.StartsWith("Switch scene"));

            // With Streamlabs Desktop and Meld Studio turned on in Settings > Platforms.
            foreach (var app in new[] { "slobs", "meld" }) session.Apps.Set(app, true);
            page.StepSearch = "switch scene";
            var scenes = page.StepMatches.Where(h => h.Title == "Switch scene").ToList();
            Assert.True(scenes.Count >= 2, "OBS, Streamlabs and Meld each have Switch scene");
            Assert.Contains(scenes, h => h.Kind == "obs.scene" && h.Label == "Switch scene (OBS Studio)");
            Assert.Contains(scenes, h => h.Kind == "slobs.scene" && h.Label == "Switch scene (Streamlabs Desktop)");
            Assert.All(scenes, h => Assert.DoesNotContain(" > ", h.Label));

            page.TriggerSearch = "raid";
            Assert.NotEmpty(page.TriggerMatches);
            Assert.All(page.TriggerMatches, h => Assert.DoesNotContain(" > ", h.Label));
        }
    }

}
